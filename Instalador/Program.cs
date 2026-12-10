using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Instalador;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool actualizar = args.Any(a => a.Equals("/actualizar", StringComparison.OrdinalIgnoreCase));
        Application.Run(new VentanaInstalador(actualizar));
    }
}

internal sealed class VentanaInstalador : Form
{
    private const string Nombre = "EscanerPro";
    private const string ClaveDesinstalar = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\EscanerPro";
    private static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";
    private static readonly Color Azul = Color.FromArgb(29, 78, 216);

    private readonly TextBox txtCarpeta = new() { Width = 360 };
    private readonly Button btnCarpeta = new() { Text = "Cambiar…", AutoSize = true };
    private readonly CheckBox chkEscritorio = new() { Text = "Crear acceso directo en el escritorio", Checked = true, AutoSize = true };
    private readonly CheckBox chkAbrir = new() { Text = "Abrir EscanerPro al terminar", Checked = true, AutoSize = true };
#if OFICINA
    private const string Impresora = "Impresora CoWorking";
    private const string IpImpresora = "192.168.1.139";
    private readonly CheckBox chkImpresora = new() { Text = $"Instalar «{Impresora}» ({IpImpresora}) como predeterminada", Checked = true, AutoSize = true };
#endif
    private readonly Button btnInstalar = new() { Text = "Instalar", Width = 120, Height = 34, BackColor = Azul, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
    private readonly Button btnCancelar = new() { Text = "Cancelar", Width = 100, Height = 34 };
    private readonly ProgressBar barra = new() { Width = 460, Height = 8, Visible = false };
    private readonly Label lblEstado = new() { AutoSize = true, ForeColor = Color.FromArgb(71, 85, 105) };
    private bool _instalando, _terminado;
    private readonly bool _actualizar;

    public VentanaInstalador(bool actualizar = false)
    {
        _actualizar = actualizar;
#if OFICINA
        Text = $"Instalar {Nombre} {Version} + Impresora CoWorking";
#else
        Text = $"Instalar {Nombre} {Version}";
#endif
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
#if OFICINA
        ClientSize = new Size(560, 420);
#else
        ClientSize = new Size(520, 360);
#endif
        BackColor = Color.White;
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icono.ico");
            if (s != null) Icon = new Icon(s);
        }
        catch { }

        txtCarpeta.Text = CarpetaAnterior() ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Nombre);
        btnInstalar.FlatAppearance.BorderSize = 0;

        var encabezado = new Panel { Dock = DockStyle.Top, Height = 92 };
        encabezado.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var deg = new LinearGradientBrush(encabezado.ClientRectangle, Color.FromArgb(30, 58, 138), Color.FromArgb(37, 99, 235), 0f);
            g.FillRectangle(deg, encabezado.ClientRectangle);
            if (Icon != null) using (var ic = new Icon(Icon, 48, 48)) g.DrawIcon(ic, 24, 22);
            using var f1 = new Font("Segoe UI Semibold", 17f);
            using var f2 = new Font("Segoe UI", 9.5f);
            TextRenderer.DrawText(g, Nombre, f1, new Point(84, 18), Color.White);
            TextRenderer.DrawText(g, $"Versión {Version} · escaneo, PDF y edición de documentos", f2, new Point(86, 54), Color.FromArgb(199, 216, 255));
        };

        var cuerpo = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(28, 18, 28, 0) };
        cuerpo.Controls.Add(new Label { Text = "Carpeta de instalación:", AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
        var fila = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 12) };
        txtCarpeta.Margin = new Padding(0, 2, 6, 0);
        fila.Controls.Add(txtCarpeta);
        fila.Controls.Add(btnCarpeta);
        cuerpo.Controls.Add(fila);
#if OFICINA
        chkImpresora.Margin = new Padding(0, 0, 0, 8);
        cuerpo.Controls.Add(chkImpresora);
#endif
        cuerpo.Controls.Add(chkEscritorio);
        cuerpo.Controls.Add(chkAbrir);
        barra.Margin = new Padding(0, 18, 0, 6);
        cuerpo.Controls.Add(barra);
        cuerpo.Controls.Add(lblEstado);
#if OFICINA
        lblEstado.Text = "La impresora pedirá permiso de administrador (aviso de Windows). Si ya estaba instalada, se reutiliza.";
        lblEstado.MaximumSize = new Size(490, 0);
#else
        lblEstado.Text = "No necesita permisos de administrador. Tus ajustes y firmas se conservan.";
#endif

        var pie = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(20, 12, 20, 0), BackColor = Color.FromArgb(241, 245, 249) };
        btnCancelar.Margin = new Padding(8, 0, 0, 0);
        pie.Controls.Add(btnCancelar);
        pie.Controls.Add(btnInstalar);

        Controls.Add(cuerpo);
        Controls.Add(pie);
        Controls.Add(encabezado);
        AcceptButton = btnInstalar;

        btnCarpeta.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { SelectedPath = txtCarpeta.Text, Description = "Elige dónde instalar EscanerPro" };
            if (d.ShowDialog(this) == DialogResult.OK) txtCarpeta.Text = Path.Combine(d.SelectedPath, Nombre);
        };
        btnCancelar.Click += (_, _) => Close();
        btnInstalar.Click += async (_, _) =>
        {
            if (_terminado) { Terminar(); return; }
            await Instalar();
        };
        FormClosing += (_, e) => { if (_instalando) e.Cancel = true; };

        // Modo actualización (lo lanza EscanerPro): misma carpeta, sin preguntas; al terminar la vuelve a abrir.
        if (_actualizar)
        {
            Text = $"Actualizando {Nombre} a la versión {Version}";
            chkEscritorio.Checked = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Nombre + ".lnk"));
            chkAbrir.Checked = true;
            lblEstado.Text = "Esperando a que EscanerPro se cierre…";
            Shown += async (_, _) =>
            {
                for (int i = 0; i < 120 && Process.GetProcessesByName(Nombre).Length > 0; i++) await Task.Delay(500);
                await Instalar();
                if (_terminado) Terminar();
            };
        }
    }

    private static string? CarpetaAnterior()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(ClaveDesinstalar);
            return k?.GetValue("InstallLocation") as string;
        }
        catch { return null; }
    }

    private async Task Instalar()
    {
        string destino = txtCarpeta.Text.Trim();
        if (destino.Length == 0) return;
        // Nunca se vacía una carpeta ajena: si ya tiene otras cosas y no es una instalación de EscanerPro,
        // se instala en una subcarpeta propia.
        if (Directory.Exists(destino) && Directory.EnumerateFileSystemEntries(destino).Any()
            && !File.Exists(Path.Combine(destino, Nombre + ".exe")))
        {
            destino = Path.Combine(destino, Nombre);
            txtCarpeta.Text = destino;
        }

        // La app no puede estar abierta mientras se reemplazan sus archivos.
        while (Process.GetProcessesByName(Nombre).Length > 0)
        {
            if (MessageBox.Show(this, "EscanerPro está abierto. Ciérralo (guarda lo que estés haciendo) y pulsa Reintentar.",
                    "EscanerPro está abierto", MessageBoxButtons.RetryCancel, MessageBoxIcon.Information) != DialogResult.Retry) return;
        }

        _instalando = true;
        btnInstalar.Enabled = btnCancelar.Enabled = btnCarpeta.Enabled = txtCarpeta.Enabled = chkEscritorio.Enabled = false;
        barra.Visible = true;
        var progreso = new Progress<(int, string)>(p => { barra.Value = p.Item1; lblEstado.Text = p.Item2; });
        bool escritorio = chkEscritorio.Checked;
        try
        {
            string resumenImpresora = "";
#if OFICINA
            chkImpresora.Enabled = false;
            if (chkImpresora.Checked) resumenImpresora = await InstalarImpresora() + "\n";
#endif
            await Task.Run(() => Copiar(destino, escritorio, progreso));
            _terminado = true;
            lblEstado.Text = resumenImpresora + "¡Listo! EscanerPro quedó instalado. Lo encuentras en el menú Inicio" + (escritorio ? " y en el escritorio." : ".");
            btnInstalar.Text = "Terminar";
            btnInstalar.Enabled = true;
        }
        catch (Exception ex)
        {
            lblEstado.Text = "No se pudo instalar.";
            MessageBox.Show(this, "No se pudo instalar EscanerPro:\n\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            btnInstalar.Enabled = btnCancelar.Enabled = btnCarpeta.Enabled = txtCarpeta.Enabled = chkEscritorio.Enabled = true;
        }
        finally { _instalando = false; }
    }

    private static void Copiar(string destino, bool escritorio, IProgress<(int, string)> progreso)
    {
        progreso.Report((0, "Preparando…"));
        // Se quitan los archivos de la versión anterior (los ajustes y firmas están en %APPDATA%, no aquí).
        if (Directory.Exists(destino))
            foreach (var f in Directory.EnumerateFileSystemEntries(destino))
            {
                if (Directory.Exists(f)) Directory.Delete(f, true); else File.Delete(f);
            }
        Directory.CreateDirectory(destino);

        using var flujo = Assembly.GetExecutingAssembly().GetManifestResourceStream("paquete.zip")
                          ?? throw new InvalidOperationException("El instalador está incompleto (falta el paquete).");
        using var zip = new ZipArchive(flujo, ZipArchiveMode.Read);
        var entradas = zip.Entries.Where(e => e.Name.Length > 0).ToList();
        string raiz = Path.GetFullPath(destino) + Path.DirectorySeparatorChar;
        for (int i = 0; i < entradas.Count; i++)
        {
            var e = entradas[i];
            var ruta = Path.GetFullPath(Path.Combine(destino, e.FullName));
            if (!ruta.StartsWith(raiz, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
            e.ExtractToFile(ruta, true);
            progreso.Report((90 * (i + 1) / entradas.Count, $"Copiando archivos… {i + 1} de {entradas.Count}"));
        }

        progreso.Report((92, "Creando accesos directos…"));
        string exe = Path.Combine(destino, Nombre + ".exe");
        string menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Nombre + ".lnk");
        string esc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Nombre + ".lnk");
        CrearAcceso(menu, exe, destino);
        if (escritorio) CrearAcceso(esc, exe, destino);

        progreso.Report((96, "Registrando en Windows…"));
        string desinstalador = Path.Combine(destino, "Desinstalar.cmd");
        File.WriteAllText(desinstalador, string.Join("\r\n", new[]
        {
            "@echo off",
            "chcp 65001 >nul",
            "echo Desinstalando EscanerPro...",
            "taskkill /im EscanerPro.exe /f >nul 2>&1",
            $"del \"{menu}\" >nul 2>&1",
            $"del \"{esc}\" >nul 2>&1",
            $"reg delete \"HKCU\\{ClaveDesinstalar}\" /f >nul 2>&1",
            $"start \"\" /min cmd /c \"timeout /t 2 /nobreak >nul & rmdir /s /q \"\"{destino}\"\"\"",
            "exit",
        }) + "\r\n");

        long tamanoKb = new DirectoryInfo(destino).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024;
        using (var k = Registry.CurrentUser.CreateSubKey(ClaveDesinstalar))
        {
            k.SetValue("DisplayName", Nombre);
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", Nombre);
            k.SetValue("DisplayIcon", exe);
            k.SetValue("InstallLocation", destino);
            k.SetValue("UninstallString", $"cmd /c \"\"{desinstalador}\"\"");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, tamanoKb), RegistryValueKind.DWord);
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        }
        progreso.Report((100, "Terminado."));
    }

    private static void CrearAcceso(string lnk, string destino, string carpeta)
    {
        var tipo = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("No se pudo crear el acceso directo.");
        dynamic shell = Activator.CreateInstance(tipo)!;
        try
        {
            dynamic acceso = shell.CreateShortcut(lnk);
            acceso.TargetPath = destino;
            acceso.WorkingDirectory = carpeta;
            acceso.IconLocation = destino + ",0";
            acceso.Description = "Escanear y editar documentos";
            acceso.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

#if OFICINA
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDefaultPrinter(string nombre);

    /// <summary>
    /// Instala la impresora y el driver TWAIN (scripts de impresora.zip, elevados con el aviso de Windows) y la deja
    /// como predeterminada para el usuario que ejecuta el instalador. Devuelve un resumen de una línea.
    /// </summary>
    private async Task<string> InstalarImpresora()
    {
        barra.Visible = true;
        barra.Style = ProgressBarStyle.Marquee;
        lblEstado.Text = "Instalando la impresora (acepta el aviso de Windows)…";
        string carpeta = Path.Combine(Path.GetTempPath(), "Impresora_CoWorking_" + Guid.NewGuid().ToString("N")[..8]);
        string log = Path.Combine(carpeta, "instalacion.log");
        try
        {
            await Task.Run(() =>
            {
                using var flujo = Assembly.GetExecutingAssembly().GetManifestResourceStream("impresora.zip")
                                  ?? throw new InvalidOperationException("Falta el paquete de la impresora.");
                using var zip = new ZipArchive(flujo, ZipArchiveMode.Read);
                zip.ExtractToDirectory(carpeta, true);
            });
            var psi = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{Path.Combine(carpeta, "instalar_admin.ps1")}\" -IP {IpImpresora} -PrinterName \"{Impresora}\" -Log \"{log}\"")
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            Process p;
            try { p = Process.Start(psi)!; }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return "⚠ Impresora no instalada: no se aceptó el permiso de administrador.";
            }
            using (p)
            {
                // Muestra la última línea del registro mientras trabaja.
                while (!p.HasExited)
                {
                    await Task.Delay(400);
                    try
                    {
                        var ultima = File.Exists(log) ? File.ReadLines(log).LastOrDefault(l => l.Trim().Length > 0) : null;
                        if (ultima != null) lblEstado.Text = ultima.Replace("[impresora] ", "Impresora: ").Replace("[twain] ", "Escáner TWAIN: ");
                    }
                    catch { /* el script está escribiendo */ }
                }
                int codigo = p.ExitCode;
                // Predeterminada para ESTE usuario (el script corre como administrador, que puede ser otra cuenta).
                bool predeterminada = false;
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Windows"))
                        k.SetValue("LegacyDefaultPrinterMode", 1, RegistryValueKind.DWord);
                    predeterminada = SetDefaultPrinter(Impresora);
                }
                catch { }
                string texto = File.Exists(log) ? File.ReadAllText(log) : "";
                try { File.Copy(log, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Instalacion_Impresora_CoWorking.log"), true); } catch { }
                if ((codigo & 1) != 0)
                    return "⚠ La impresora no se pudo instalar: " + (texto.Split('\n').LastOrDefault(l => l.Contains("ERROR"))?.Trim() ?? $"código {codigo}");
                return $"✔ «{Impresora}» instalada" + (predeterminada ? " y predeterminada." : " (no se pudo dejar predeterminada).")
                       + ((codigo & 2) != 0 ? " ⚠ El driver TWAIN falló." : "");
            }
        }
        catch (Exception ex) { return "⚠ La impresora no se pudo instalar: " + ex.Message; }
        finally
        {
            barra.Style = ProgressBarStyle.Continuous;
            try { Directory.Delete(carpeta, true); } catch { }
        }
    }
#endif

    private void Terminar()
    {
        if (chkAbrir.Checked)
        {
            try { Process.Start(new ProcessStartInfo(Path.Combine(txtCarpeta.Text.Trim(), Nombre + ".exe")) { UseShellExecute = true, WorkingDirectory = txtCarpeta.Text.Trim() }); }
            catch { }
        }
        Close();
    }
}
