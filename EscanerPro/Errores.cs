using NAPS2.Scan.Exceptions;

namespace EscanerPro;

/// <summary>Traduce los errores de escaneo y decide cuáles vale la pena reintentar.</summary>
public static class Errores
{
    public static bool EsReintentable(Exception ex) => ex is
        DeviceOfflineException or DeviceCommunicationException or DeviceBusyException or
        DeviceWarmingUpException or DeviceNotFoundException or DeviceFeederEmptyException or
        ScanDriverUnknownException;

    public static string Explicar(Exception ex) => ex switch
    {
        DeviceFeederEmptyException => "El escáner dice que no hay papel en el alimentador.\n\nRevisa que las hojas estén bien metidas y vuelve a escanear.",
        DevicePaperJamException => "Hay un atasco de papel en el escáner.\n\nRetira la hoja atascada y vuelve a escanear.",
        DeviceCoverOpenException => "La tapa del escáner está abierta. Ciérrala y vuelve a escanear.",
        DeviceBusyException => "El escáner está ocupado (quizás alguien más está escaneando o imprimiendo).\n\nEspera unos segundos y vuelve a intentar.",
        DeviceWarmingUpException => "El escáner se está calentando. Espera unos segundos y vuelve a intentar.",
        DeviceOfflineException or DeviceNotFoundException or DeviceCommunicationException =>
            "No se pudo comunicar con el escáner después de varios intentos.\n\nRevisa que la impresora esté encendida y conectada a la red, y vuelve a intentar.",
        NoDuplexSupportException => "Este escáner (o este tipo de driver) no permite escanear a dos caras.\n\nPrueba con «Tipo: Red (eSCL)».",
        NoFeederSupportException => "Este escáner no tiene alimentador de documentos. Elige «Vidrio» en Origen.",
        _ => "No se pudo escanear:\n\n" + ex.Message,
    } + $"\n\n(Detalles en {Registro.Archivo})";
}

/// <summary>Registro de errores en %APPDATA%\EscanerPro\registro.log (para diagnosticar fallos).</summary>
public static class Registro
{
    public static readonly string Archivo = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EscanerPro", "registro.log");

    public static void Escribir(string texto)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Archivo)!);
            var info = new FileInfo(Archivo);
            if (info.Exists && info.Length > 1_000_000) info.Delete();
            File.AppendAllText(Archivo, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {texto}{Environment.NewLine}");
        }
        catch { /* el registro nunca debe romper la app */ }
    }
}
