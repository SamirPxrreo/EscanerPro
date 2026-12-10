using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace EscanerPro;

/// <summary>
/// Actualizaciones desde GitHub Releases: consulta la última versión publicada en el repositorio y, si es
/// más nueva que la instalada, descarga su instalador (Instalar_EscanerPro_X.Y.Z.exe) para ejecutarlo.
/// Para publicar una versión nueva ver docs/PUBLICAR.md.
/// </summary>
public static class Actualizador
{
    public const string Repositorio = "SamirPxrreo/EscanerPro";
    public static string PaginaVersiones => $"https://github.com/{Repositorio}/releases";

    public sealed record Novedad(Version Numero, string Etiqueta, string UrlInstalador, string NombreInstalador, long Tamano, string Notas);

    public static Version VersionActual
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    private static HttpClient NuevoCliente(TimeSpan espera)
    {
        var http = new HttpClient { Timeout = espera };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("EscanerPro", VersionActual.ToString()));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    /// <summary>Devuelve la versión publicada si es más nueva que la instalada; null si no hay (o no hay internet).</summary>
    public static async Task<Novedad?> Buscar(CancellationToken cancelar = default)
    {
        using var http = NuevoCliente(TimeSpan.FromSeconds(15));
        using var resp = await http.GetAsync($"https://api.github.com/repos/{Repositorio}/releases/latest", cancelar);
        if (!resp.IsSuccessStatusCode) return null;   // 404 = todavía no hay versiones publicadas
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cancelar));
        var raiz = doc.RootElement;
        if (raiz.TryGetProperty("draft", out var b) && b.GetBoolean()) return null;
        if (raiz.TryGetProperty("prerelease", out b) && b.GetBoolean()) return null;
        var etiqueta = raiz.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(etiqueta.TrimStart('v', 'V'), out var numero)) return null;
        numero = new Version(numero.Major, numero.Minor, Math.Max(0, numero.Build));
        if (numero <= VersionActual) return null;

        foreach (var a in raiz.GetProperty("assets").EnumerateArray())
        {
            var nombre = a.GetProperty("name").GetString() ?? "";
            if (!nombre.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !nombre.Contains("Instalar", StringComparison.OrdinalIgnoreCase)) continue;
            var notas = raiz.TryGetProperty("body", out var cuerpo) ? cuerpo.GetString() ?? "" : "";
            return new Novedad(numero, etiqueta, a.GetProperty("browser_download_url").GetString()!, nombre, a.GetProperty("size").GetInt64(), notas.Trim());
        }
        return null;
    }

    /// <summary>Descarga el instalador a la carpeta temporal. Informa el porcentaje.</summary>
    public static async Task<string> Descargar(Novedad n, IProgress<int>? progreso, CancellationToken cancelar)
    {
        var carpeta = Path.Combine(Path.GetTempPath(), "EscanerPro_actualizacion");
        Directory.CreateDirectory(carpeta);
        var destino = Path.Combine(carpeta, n.NombreInstalador);
        var parcial = destino + ".descargando";
        using var http = NuevoCliente(TimeSpan.FromMinutes(30));
        using var resp = await http.GetAsync(n.UrlInstalador, HttpCompletionOption.ResponseHeadersRead, cancelar);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? n.Tamano;
        await using (var origen = await resp.Content.ReadAsStreamAsync(cancelar))
        await using (var archivo = File.Create(parcial))
        {
            var buffer = new byte[1 << 16];
            long leidos = 0; int ultimo = -1, n2;
            while ((n2 = await origen.ReadAsync(buffer, cancelar)) > 0)
            {
                await archivo.WriteAsync(buffer.AsMemory(0, n2), cancelar);
                leidos += n2;
                int pct = total > 0 ? (int)(leidos * 100 / total) : 0;
                if (pct != ultimo) { ultimo = pct; progreso?.Report(pct); }
            }
        }
        if (total > 0 && new FileInfo(parcial).Length != total) throw new IOException("La descarga quedó incompleta. Inténtalo de nuevo.");
        File.Move(parcial, destino, true);
        return destino;
    }
}
