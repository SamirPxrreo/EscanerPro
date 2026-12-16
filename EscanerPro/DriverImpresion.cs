using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Win32;

namespace EscanerPro;

/// <summary>
/// Cambio del driver de impresión de las Ricoh M 320F: el V4 «PCL6 V4 Driver for Universal Print» imprime una sola
/// copia aunque se pidan varias. Si alguna impresora del PC lo usa, se ofrece pasarla al driver clásico oficial
/// «RICOH M 320F PCL 6» 1.02, descargado de support.ricoh.com (no se redistribuye con la app).
/// </summary>
public static class DriverImpresion
{
    public const string DriverV4 = "PCL6 V4 Driver for Universal Print";
    public const string DriverNuevo = "RICOH M 320F PCL 6";
    public const string UrlPaquete = "https://support.ricoh.com/bb/pub_e/dr_ut_e/0001344/0001344886/V102/z05019L16.exe";

    /// <summary>Nombres de las impresoras que usan el driver V4 (lectura del registro, no requiere administrador).</summary>
    public static List<string> ImpresorasConV4()
    {
        var lista = new List<string>();
        try
        {
            using var raiz = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Print\Printers");
            if (raiz == null) return lista;
            foreach (var nombre in raiz.GetSubKeyNames())
            {
                using var k = raiz.OpenSubKey(nombre);
                if (string.Equals(k?.GetValue("Printer Driver") as string, DriverV4, StringComparison.OrdinalIgnoreCase))
                    lista.Add(nombre);
            }
        }
        catch { }
        return lista;
    }

    /// <summary>
    /// Descarga el driver de Ricoh y ejecuta el cambio elevado (aviso de Windows). Devuelve un mensaje para el usuario.
    /// </summary>
    public static async Task<(bool Ok, string Mensaje)> Actualizar(IProgress<string> progreso, CancellationToken cancelar)
    {
        string carpeta = Path.Combine(Path.GetTempPath(), "EscanerPro_driver_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(carpeta);
        string paquete = Path.Combine(carpeta, "z05019L16.exe");
        string script = Path.Combine(carpeta, "actualizar_driver.ps1");
        string log = Path.Combine(carpeta, "registro.txt");
        try
        {
            progreso.Report("Descargando el driver de Ricoh…");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("EscanerPro/" + Actualizador.VersionActual);
                using var resp = await http.GetAsync(UrlPaquete, HttpCompletionOption.ResponseHeadersRead, cancelar);
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? 0, leidos = 0;
                await using var origen = await resp.Content.ReadAsStreamAsync(cancelar);
                await using var archivo = File.Create(paquete);
                var buffer = new byte[1 << 16]; int n, ultimo = -1;
                while ((n = await origen.ReadAsync(buffer, cancelar)) > 0)
                {
                    await archivo.WriteAsync(buffer.AsMemory(0, n), cancelar);
                    leidos += n;
                    int pct = total > 0 ? (int)(leidos * 100 / total) : 0;
                    if (pct != ultimo) { ultimo = pct; progreso.Report($"Descargando el driver de Ricoh… {pct} %"); }
                }
            }

            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("actualizar_driver.ps1")
                           ?? throw new InvalidOperationException("Falta el script del driver."))
            await using (var f = File.Create(script))
                await s.CopyToAsync(f, cancelar);

            progreso.Report("Instalando el driver (acepta el aviso de Windows)…");
            var psi = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\" -Paquete \"{paquete}\" -Log \"{log}\"")
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            Process p;
            try { p = Process.Start(psi)!; }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return (false, "No se aceptó el permiso de administrador. El driver no se cambió.");
            }
            using (p)
            {
                while (!p.HasExited)
                {
                    await Task.Delay(400, cancelar);
                    try
                    {
                        var ultima = File.Exists(log) ? File.ReadLines(log).LastOrDefault(l => l.Trim().Length > 0) : null;
                        if (ultima != null) progreso.Report(ultima);
                    }
                    catch { /* el script está escribiendo */ }
                }
                string texto = File.Exists(log) ? File.ReadAllText(log) : "";
                Registro.Escribir("Driver de impresión:\n" + texto.Trim());
                if (p.ExitCode == 1)
                    return (false, "No se pudo cambiar el driver:\n\n" +
                        (texto.Split('\n').LastOrDefault(l => l.StartsWith("ERROR"))?.Trim() ?? "código " + p.ExitCode));
                return (true, ImpresorasConV4().Count == 0
                    ? $"Listo: las impresoras Ricoh usan ahora el driver «{DriverNuevo}». Ya imprimen varias copias."
                    : "El driver nuevo quedó instalado, pero alguna impresora no se pudo cambiar. Revisa el registro de EscanerPro.");
            }
        }
        finally
        {
            try { Directory.Delete(carpeta, true); } catch { }
        }
    }
}
