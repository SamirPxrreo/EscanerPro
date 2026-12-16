using System.Text.Json;

namespace EscanerPro;

/// <summary>Preferencias del usuario, guardadas en %APPDATA%\EscanerPro\ajustes.json.</summary>
public class Ajustes
{
    public string Driver { get; set; } = "Twain";
    public string? DispositivoId { get; set; }
    public int FiltroEscaneo { get; set; }
    /// <summary>Versión nueva que el usuario decidió no instalar (no se vuelve a ofrecer).</summary>
    public string? VersionOmitida { get; set; }
    /// <summary>El usuario pidió no volver a ofrecer el cambio del driver de impresión V4.</summary>
    public bool DriverV4Omitido { get; set; }
    public int Origen { get; set; } = 1;       // 0 Vidrio, 1 Alimentador, 2 Dúplex
    public int Color { get; set; } = 0;        // 0 Color, 1 Grises, 2 B/N
    public int Dpi { get; set; } = 300;
    public int Tamano { get; set; } = 0;       // 0 Carta, 1 Oficio, 2 A4
    public int Formato { get; set; } = 0;      // FormatoSalida
    public int CalidadJpg { get; set; } = 85;
    /// <summary>Carpeta predeterminada de guardado: Documentos\Escáner Pro.</summary>
    public static string CarpetaPredeterminada =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Escáner Pro");
    public string Carpeta { get; set; } = CarpetaPredeterminada;
    /// <summary>Versión 1.0.1: la carpeta pasa a ser Documentos\Escáner Pro una vez para todos.</summary>
    public bool CarpetaMigrada { get; set; }
    public string NombreBase { get; set; } = "Escaneo_{fecha}";
    public bool AbrirCarpeta { get; set; } = true;
    public bool MostrarDriver { get; set; }
    public bool QuitarEnBlanco { get; set; }
    public bool Enderezar { get; set; }
    public bool RecortarBordes { get; set; }
    public bool CorregirOrientacion { get; set; } = true;
    public int Brillo { get; set; }
    public int Contraste { get; set; }
    public int Separar { get; set; }          // Separacion
    public bool Ocr { get; set; } = true;
    public int IdiomaOcr { get; set; } = 0;   // 0 Español, 1 Inglés, 2 Español + Inglés
    public bool PdfA { get; set; }

    private static readonly string Archivo = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EscanerPro", "ajustes.json");

    public static Ajustes Cargar()
    {
        try
        {
            if (File.Exists(Archivo))
            {
                var aj = JsonSerializer.Deserialize<Ajustes>(File.ReadAllText(Archivo)) ?? new Ajustes();
                if (!aj.CarpetaMigrada || string.IsNullOrWhiteSpace(aj.Carpeta))
                {
                    aj.Carpeta = CarpetaPredeterminada;
                    aj.CarpetaMigrada = true;
                }
                return aj;
            }
        }
        catch { /* archivo dañado: usar valores por defecto */ }
        return new Ajustes { CarpetaMigrada = true };
    }

    public void Guardar()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Archivo)!);
            File.WriteAllText(Archivo, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* no crítico */ }
    }

    /// <summary>Reemplaza {fecha} y {hora} en el nombre base.</summary>
    public static string ExpandirNombre(string plantilla)
    {
        var n = plantilla.Replace("{fecha}", DateTime.Now.ToString("yyyy-MM-dd"))
                         .Replace("{hora}", DateTime.Now.ToString("HH-mm-ss"));
        foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
        return string.IsNullOrWhiteSpace(n) ? "Escaneo" : n;
    }
}
