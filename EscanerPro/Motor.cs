using NAPS2.Images;
using NAPS2.Images.Gdi;
using NAPS2.Images.Transforms;
using NAPS2.Ocr;
using NAPS2.Pdf;
using NAPS2.Scan;

namespace EscanerPro;

public enum FormatoSalida { PdfUnico, PdfPorPagina, Jpg, Png }
public enum Separacion { Ninguna, HojaEnBlanco, CodigoDeBarras }

public class AjustesEscaneo
{
    public Driver Driver { get; set; } = Driver.Twain;
    public ScanDevice? Dispositivo { get; set; }
    public PaperSource Origen { get; set; } = PaperSource.Feeder;
    public BitDepth Color { get; set; } = BitDepth.Color;
    public int Dpi { get; set; } = 300;
    public PageSize Tamano { get; set; } = PageSize.Letter;
    public int Brillo { get; set; }      // -1000 .. 1000
    public int Contraste { get; set; }   // -1000 .. 1000
    public bool MostrarInterfazDriver { get; set; }
    public bool QuitarEnBlanco { get; set; }
    public bool Enderezar { get; set; }
    public bool RecortarBordes { get; set; }
    public bool DetectarCodigos { get; set; }
}

public class AjustesGuardado
{
    public FormatoSalida Formato { get; set; }
    public string Carpeta { get; set; } = "";
    public string NombreBase { get; set; } = "Escaneo";
    public int CalidadJpg { get; set; } = 85;
    public Separacion Separar { get; set; }
    public bool Ocr { get; set; }
    public string IdiomaOcr { get; set; } = "spa";
    public bool PdfA { get; set; }
    public string? Contrasena { get; set; }
}

/// <summary>Envuelve NAPS2.Sdk (LGPL 2.1): escaneo TWAIN/WIA/eSCL, OCR (Tesseract) y exportación.</summary>
public sealed class Motor : IDisposable
{
    private readonly ScanningContext _ctx;
    private readonly ScanController _scan;

    public Motor()
    {
        _ctx = new ScanningContext(new GdiImageContext());
        // Los drivers TWAIN suelen ser de 32 bits (como el de la Ricoh M 320):
        // NAPS2 usa un proceso auxiliar de 32 bits (NAPS2.Worker.exe) para hablar con ellos.
        _ctx.SetUpWin32Worker();
        // OCR: tesseract.exe viene en NAPS2.Tesseract.Binaries; los idiomas en la carpeta tessdata.
        _ctx.OcrEngine = TesseractOcrEngine.Bundled(Path.Combine(AppContext.BaseDirectory, "tessdata"));
        // Que los errores del driver lleguen como excepciones (para reintentar o explicarlos),
        // en vez de terminar el escaneo en silencio con cero páginas.
        _scan = new ScanController(_ctx) { PropagateErrors = true };
    }

    public Task<List<ScanDevice>> BuscarDispositivos(Driver driver) =>
        driver == Driver.Escl ? BuscarEnRed() : _scan.GetDeviceList(driver);

    /// <summary>
    /// Todos los escáneres de red que ve Windows, sin instalar drivers del fabricante:
    /// eSCL/AirScan anunciados en la red, los escáneres WSD que Windows ya agregó (vía WIA) y las
    /// impresoras con puerto TCP/IP de Windows que responden eSCL aunque no se anuncien.
    /// </summary>
    public async Task<List<ScanDevice>> BuscarEnRed()
    {
        var escl = SinFallar(_scan.GetDeviceList(Driver.Escl));
        var wia = SinFallar(_scan.GetDeviceList(Driver.Wia));
        var ips = Task.Run(() => IpsDeImpresorasWindows().Union(HostsRecordados(), StringComparer.OrdinalIgnoreCase).ToList());
        await Task.WhenAll(escl, wia, ips);

        var lista = new List<ScanDevice>();
        // eSCL: cada impresora puede anunciarse dos veces (https:443 y http:631); se prefiere https.
        foreach (var g in escl.Result.GroupBy(d => d.ID))
            lista.Add(g.OrderByDescending(d => (d.ConnectionUri ?? "").StartsWith("https", StringComparison.OrdinalIgnoreCase)).First());

        // Impresoras de Windows (puerto TCP/IP) que no se anunciaron: se les pregunta directamente.
        var conocidas = new HashSet<string>(lista.Select(d => HostDe(d.ConnectionUri)).Where(h => h != null)!, StringComparer.OrdinalIgnoreCase);
        var sondas = ips.Result.Where(ip => !conocidas.Contains(ip)).Select(ip => ProbarEscl(ip)).ToList();
        foreach (var d in await Task.WhenAll(sondas))
            if (d != null) lista.Add(d);

        // WSD por WIA (p. ej. HP que Windows agregó sola): se marca para distinguirla.
        foreach (var d in wia.Result)
        {
            // Windows los nombra «DEV132405 (HP LaserJet …)»: se deja solo el modelo.
            var m = System.Text.RegularExpressions.Regex.Match(d.Name, @"^\S+\s*\((.+)\)$");
            lista.Add(new ScanDevice(Driver.Wia, d.ID, (m.Success ? m.Groups[1].Value : d.Name) + " · WSD", d.IconUri!, d.ConnectionUri!));
        }

        // Escáneres WSD de la red que Windows todavía no agregó (p. ej. Epson L355): se listan para
        // que con un clic se abra el asistente de Windows que los agrega (sin drivers del fabricante).
        try
        {
            var hosts = new HashSet<string>(lista.Select(d => HostDe(d.ConnectionUri)).Where(h => h != null)!, StringComparer.OrdinalIgnoreCase);
            foreach (var (ip, nombre, modelo) in await BuscarWsd())
            {
                if (hosts.Contains(ip)) continue;
                if (wia.Result.Any(d => modelo.Length > 0 && d.Name.Contains(modelo, StringComparison.OrdinalIgnoreCase))) continue;
                lista.Add(new ScanDevice(Driver.Wia, PrefijoSinAgregar + ip, $"{nombre} ({ip}) · agregar a Windows", null!, $"http://{ip}/"));
            }
        }
        catch (Exception ex) { Registro.Escribir("Búsqueda WSD: " + ex.Message); }

        RecordarHosts(lista.Where(d => d.Driver == Driver.Escl).Select(d => HostDe(d.ConnectionUri)).OfType<string>());
        Registro.Escribir("Escáneres de red: " + string.Join("; ", lista.Select(d => $"{d.Name} [{d.Driver}]")));
        return lista;

        static async Task<List<ScanDevice>> SinFallar(Task<List<ScanDevice>> t)
        {
            try { return await t; } catch (Exception ex) { Registro.Escribir("Búsqueda de escáneres: " + ex.Message); return new(); }
        }
    }

    /// <summary>ID de los escáneres WSD encontrados en la red que Windows aún no tiene agregados.</summary>
    public const string PrefijoSinAgregar = "wsd-sin-agregar:";

    /// <summary>WS-Discovery: escáneres WSD que responden en la red local (IP, nombre, modelo).</summary>
    private static async Task<List<(string Ip, string Nombre, string Modelo)>> BuscarWsd()
    {
        var hallados = new Dictionary<string, (string Direccion, string XAddr)>(StringComparer.OrdinalIgnoreCase);
        string probe = $"""
            <?xml version="1.0" encoding="utf-8"?><soap:Envelope xmlns:soap="http://www.w3.org/2003/05/soap-envelope" xmlns:wsa="http://schemas.xmlsoap.org/ws/2004/08/addressing" xmlns:wsd="http://schemas.xmlsoap.org/ws/2005/04/discovery" xmlns:wscn="http://schemas.microsoft.com/windows/2006/08/wdp/scan"><soap:Header><wsa:To>urn:schemas-xmlsoap-org:ws:2005:04:discovery</wsa:To><wsa:Action>http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe</wsa:Action><wsa:MessageID>urn:uuid:{Guid.NewGuid()}</wsa:MessageID></soap:Header><soap:Body><wsd:Probe><wsd:Types>wscn:ScanDeviceType</wsd:Types></wsd:Probe></soap:Body></soap:Envelope>
            """;
        var datos = System.Text.Encoding.UTF8.GetBytes(probe);
        using var udp = new System.Net.Sockets.UdpClient(0);
        var grupo = new System.Net.IPEndPoint(System.Net.IPAddress.Parse("239.255.255.250"), 3702);
        for (int i = 0; i < 2; i++) { await udp.SendAsync(datos, datos.Length, grupo); await Task.Delay(150); }
        var fin = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < fin)
        {
            var recibir = udp.ReceiveAsync();
            if (await Task.WhenAny(recibir, Task.Delay(fin - DateTime.UtcNow)) != recibir) break;
            var r = recibir.Result;
            var xml = System.Text.Encoding.UTF8.GetString(r.Buffer);
            if (!xml.Contains("ScanDeviceType", StringComparison.Ordinal)) continue;
            var ip = r.RemoteEndPoint.Address.ToString();
            var dir = System.Text.RegularExpressions.Regex.Match(xml, @"<[\w]*:?Address>\s*([^<]+?)\s*</").Groups[1].Value;
            var xaddr = System.Text.RegularExpressions.Regex.Match(xml, @"<[\w]*:?XAddrs>\s*([^\s<]+)").Groups[1].Value;
            hallados.TryAdd(ip, (dir, xaddr));
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        var tareas = hallados.Select(async h =>
        {
            string nombre = "", modelo = "";
            try
            {
                // WS-Transfer Get: el dispositivo devuelve su nombre y modelo.
                var get = $"""
                    <?xml version="1.0" encoding="utf-8"?><soap:Envelope xmlns:soap="http://www.w3.org/2003/05/soap-envelope" xmlns:wsa="http://schemas.xmlsoap.org/ws/2004/08/addressing"><soap:Header><wsa:To>{h.Value.Direccion}</wsa:To><wsa:Action>http://schemas.xmlsoap.org/ws/2004/09/transfer/Get</wsa:Action><wsa:MessageID>urn:uuid:{Guid.NewGuid()}</wsa:MessageID><wsa:ReplyTo><wsa:Address>http://schemas.xmlsoap.org/ws/2004/08/addressing/role/anonymous</wsa:Address></wsa:ReplyTo></soap:Header><soap:Body/></soap:Envelope>
                    """;
                var resp = await http.PostAsync(h.Value.XAddr, new StringContent(get, System.Text.Encoding.UTF8, "application/soap+xml"));
                var xml = await resp.Content.ReadAsStringAsync();
                nombre = System.Text.RegularExpressions.Regex.Match(xml, @"FriendlyName[^>]*>\s*([^<]+?)\s*<").Groups[1].Value;
                modelo = System.Text.RegularExpressions.Regex.Match(xml, @"ModelName[^>]*>\s*([^<]+?)\s*<").Groups[1].Value;
                var fabricante = System.Text.RegularExpressions.Regex.Match(xml, @"Manufacturer[^>]*>\s*([^<]+?)\s*<").Groups[1].Value;
                if (modelo.Length > 0 && fabricante.Length > 0 && !modelo.Contains(fabricante, StringComparison.OrdinalIgnoreCase))
                    nombre = $"{fabricante} {modelo}";
                else if (modelo.Length > 0) nombre = modelo;
            }
            catch { }
            return (h.Key, nombre.Length > 0 ? System.Net.WebUtility.HtmlDecode(nombre) : "Escáner WSD", modelo);
        });
        return (await Task.WhenAll(tareas)).ToList();
    }

    /// <summary>
    /// Agrega a Windows un escáner WSD de la red (lo mismo que «Agregar un dispositivo», sin drivers del
    /// fabricante). Devuelve null si quedó agregado, o el motivo si no se pudo.
    /// </summary>
    public static async Task<string?> AgregarWsdAWindows(string nombre)
    {
        const string aqs = "System.Devices.Aep.ProtocolId:=\"{782232aa-a2f9-4993-971b-aedc551346b0}\"";
        var lista = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(aqs,
            new[] { "System.Devices.Aep.IsPaired" }, Windows.Devices.Enumeration.DeviceInformationKind.AssociationEndpoint);
        string modelo = nombre.Contains(' ') ? nombre[(nombre.IndexOf(' ') + 1)..] : nombre;
        var dev = lista.FirstOrDefault(d => d.Name.Contains(nombre, StringComparison.OrdinalIgnoreCase))
                  ?? lista.FirstOrDefault(d => d.Name.Contains(modelo, StringComparison.OrdinalIgnoreCase));
        Registro.Escribir("WSD en Windows: " + string.Join("; ", lista.Select(d => d.Name + (d.Pairing.IsPaired ? " [agregado]" : ""))));
        if (dev == null) return "Windows no la encontró en la red.";
        if (dev.Pairing.IsPaired) return null;
        if (!dev.Pairing.CanPair) return "Windows no permite agregarla automáticamente.";
        var r = await dev.Pairing.PairAsync();
        Registro.Escribir($"Agregar '{dev.Name}' a Windows: {r.Status}");
        return r.Status is Windows.Devices.Enumeration.DevicePairingResultStatus.Paired
                        or Windows.Devices.Enumeration.DevicePairingResultStatus.AlreadyPaired
            ? null : $"Windows respondió: {r.Status}.";
    }

    private static string ArchivoRed => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EscanerPro", "escaneres_red.txt");

    /// <summary>IPs de escáneres eSCL encontrados antes: se les pregunta directo aunque no se anuncien.</summary>
    private static IEnumerable<string> HostsRecordados()
    {
        try { return File.Exists(ArchivoRed) ? File.ReadAllLines(ArchivoRed).Select(l => l.Trim()).Where(l => l.Length > 0).ToList() : new List<string>(); }
        catch { return new List<string>(); }
    }

    private static void RecordarHosts(IEnumerable<string> nuevos)
    {
        try
        {
            var todos = HostsRecordados().Union(nuevos, StringComparer.OrdinalIgnoreCase).Take(50).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(ArchivoRed)!);
            File.WriteAllLines(ArchivoRed, todos);
        }
        catch { }
    }

    private static string? HostDe(string? uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var u) ? u.Host.Trim('[', ']') : null;

    /// <summary>IPs de las impresoras instaladas en Windows con puerto TCP/IP estándar.</summary>
    private static List<string> IpsDeImpresorasWindows()
    {
        var ips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var puertos = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Print\Monitors\Standard TCP/IP Port\Ports");
            if (puertos != null)
                foreach (var n in puertos.GetSubKeyNames())
                {
                    using var k = puertos.OpenSubKey(n);
                    var h = new[] { k?.GetValue("IPAddress") as string, k?.GetValue("HostName") as string }
                        .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
                    if (!string.IsNullOrEmpty(h)) ips.Add(h);
                }
        }
        catch (Exception ex) { Registro.Escribir("Puertos de impresoras: " + ex.Message); }
        return ips.ToList();
    }

    /// <summary>Pregunta a una IP si tiene escáner eSCL (https y luego http). Null si no responde.</summary>
    private static async Task<ScanDevice?> ProbarEscl(string host)
    {
        using var http = new HttpClient(new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true,   // las impresoras usan certificados propios
        }) { Timeout = TimeSpan.FromSeconds(4) };
        var h = host.Contains(':') ? $"[{host}]" : host;
        foreach (var raiz in new[] { $"https://{h}:443/eSCL", $"http://{h}:80/eSCL", $"http://{h}:631/eSCL" })
        {
            try
            {
                var xml = await http.GetStringAsync(raiz + "/ScannerCapabilities");
                if (!xml.Contains("ScannerCapabilities", StringComparison.Ordinal)) continue;
                var modelo = System.Text.RegularExpressions.Regex.Match(xml, @"<pwg:MakeAndModel>\s*([^<]+?)\s*</pwg:MakeAndModel>").Groups[1].Value;
                var uuid = System.Text.RegularExpressions.Regex.Match(xml, @"<scan:UUID>\s*([^<]+?)\s*</scan:UUID>").Groups[1].Value;
                if (modelo.Length == 0) modelo = "Escáner de red";
                return new ScanDevice(Driver.Escl, uuid.Length > 0 ? uuid : host, $"{modelo} ({host})", null!, raiz);
            }
            catch { }
        }
        return null;
    }

    /// <summary>
    /// Para el escáner TWAIN de Ricoh, devuelve la MISMA impresora por red (eSCL), conectando
    /// directamente a su IP. La IP es la que tiene elegida el driver TWAIN de Ricoh
    /// (GXETTNCFG.ini → [Device] Default=IP). No se usa la búsqueda automática en la red porque a
    /// veces no responde a tiempo y podría elegir otra impresora (en la oficina hay dos M 320F).
    /// </summary>
    public Task<ScanDevice?> BuscarEquivalenteEscl(ScanDevice twain)
    {
        var ip = IpDelDriverRicoh();
        if (ip == null || !System.Net.IPAddress.TryParse(ip, out var dir)) return Task.FromResult<ScanDevice?>(null);
        var host = dir.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip;
        return Task.FromResult<ScanDevice?>(
            new ScanDevice(Driver.Escl, ip, $"RICOH M 320F ({ip})", null!, $"https://{host}:443/eSCL"));
    }

    /// <summary>
    /// Con la pantalla apagada (reposo) la Ricoh responde "alimentador vacío" aunque tenga hojas.
    /// Se la despierta por red y se le pregunta cada segundo hasta que las vea.
    /// Devuelve true si detectó papel (o si no se pudo consultar: entonces se intenta igual).
    /// </summary>
    public async Task<bool> EsperarHojasEscl(ScanDevice escl, TimeSpan maximo, Action<int> segundos, CancellationToken cancelar)
    {
        if (!System.Net.IPAddress.TryParse(escl.ID, out var dir)) return true;
        var host = dir.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{escl.ID}]" : escl.ID;
        using var manejador = new HttpClientHandler
        {
            // La impresora usa un certificado propio (autofirmado); solo se consulta su estado.
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
        };
        using var http = new HttpClient(manejador) { Timeout = TimeSpan.FromSeconds(4) };
        var inicio = DateTime.UtcNow;
        var ultimoDespertar = DateTime.MinValue;
        while (true)
        {
            string? estado;
            try
            {
                var xml = await http.GetStringAsync($"https://{host}/eSCL/ScannerStatus", cancelar);
                var m = System.Text.RegularExpressions.Regex.Match(xml, @"<scan:AdfState>\s*(\w+)\s*</scan:AdfState>");
                estado = m.Success ? m.Groups[1].Value : "";
            }
            catch (OperationCanceledException) when (cancelar.IsCancellationRequested) { throw; }
            catch { return true; } // no se pudo preguntar: que lo intente NAPS2
            if (estado != "ScannerAdfEmpty") return true;

            // Dormida (pantalla apagada), la impresora no ve las hojas. Se la despierta como si alguien
            // tocara un botón, con la orden estándar «identificar impresora» (hace parpadear la
            // pantalla; no imprime nada). Se repite cada 10 s por si vuelve a dormirse.
            if (DateTime.UtcNow - ultimoDespertar > TimeSpan.FromSeconds(10))
            {
                ultimoDespertar = DateTime.UtcNow;
                await DespertarImpresora(http, host, cancelar);
            }
            var pasados = DateTime.UtcNow - inicio;
            if (pasados >= maximo) return false;
            segundos((int)pasados.TotalSeconds);
            await Task.Delay(1000, cancelar);
        }
    }

    /// <summary>Envía IPP Identify-Printer (acción «flash») al puerto 631. Devuelve true si la impresora lo aceptó.</summary>
    public static async Task<bool> DespertarImpresora(HttpClient http, string host, CancellationToken cancelar)
    {
        try
        {
            var ms = new MemoryStream();
            void B(params byte[] b) => ms.Write(b);
            void Attr(byte tag, string nombre, string valor)
            {
                var n = System.Text.Encoding.ASCII.GetBytes(nombre); var v = System.Text.Encoding.UTF8.GetBytes(valor);
                B(tag, (byte)(n.Length >> 8), (byte)n.Length); B(n);
                B((byte)(v.Length >> 8), (byte)v.Length); B(v);
            }
            B(1, 1, 0x00, 0x3C, 0, 0, 0, 1, 0x01); // IPP 1.1, Identify-Printer, request-id 1, operation attributes
            Attr(0x47, "attributes-charset", "utf-8");
            Attr(0x48, "attributes-natural-language", "es");
            Attr(0x45, "printer-uri", $"ipp://{host}/ipp/print");
            Attr(0x44, "identify-actions", "flash");
            B(0x03);
            using var cuerpo = new ByteArrayContent(ms.ToArray());
            cuerpo.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/ipp");
            using var r = await http.PostAsync($"http://{host}:631/ipp/print", cuerpo, cancelar);
            var resp = await r.Content.ReadAsByteArrayAsync(cancelar);
            bool ok = r.IsSuccessStatusCode && resp.Length >= 4 && resp[2] == 0 && resp[3] < 0x80; // status successful-ok*
            Registro.Escribir($"Despertar impresora {host}: {(ok ? "aceptado" : $"respuesta {(int)r.StatusCode} {(resp.Length >= 4 ? $"0x{resp[2]:X2}{resp[3]:X2}" : "")}")}");
            return ok;
        }
        catch (OperationCanceledException) when (cancelar.IsCancellationRequested) { throw; }
        catch (Exception ex) { Registro.Escribir($"Despertar impresora {host}: {ex.Message}"); return false; }
    }

    private static string? IpDelDriverRicoh()
    {
        try
        {
            var ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "twain_32", "Ricoh", "M320N", "GXETTNCFG.ini");
            if (!File.Exists(ini)) return null;
            bool enDevice = false;
            foreach (var linea in File.ReadAllLines(ini))
            {
                var l = linea.Trim();
                if (l.StartsWith("[")) enDevice = l.Equals("[Device]", StringComparison.OrdinalIgnoreCase);
                else if (enDevice && l.StartsWith("Default=", StringComparison.OrdinalIgnoreCase))
                    return l["Default=".Length..].Trim();
            }
        }
        catch { }
        return null;
    }

    /// <summary>Exporta a un PDF (para la vista previa). Con idiomaOcr != null incluye el texto reconocido.</summary>
    public async Task ExportarPdf(IList<ProcessedImage> paginas, string ruta, string? idiomaOcr)
    {
        var ocr = idiomaOcr != null ? new OcrParams(idiomaOcr, OcrMode.Fast, 120) : null;
        await new PdfExporter(_ctx).Export(ruta, paginas.ToList(), new PdfExportParams(), ocr);
    }

    /// <summary>
    /// Reconoce el texto de una imagen guardada en disco y devuelve las palabras y líneas con su
    /// posición (en píxeles de esa imagen). Devuelve null si Tesseract no pudo procesarla.
    /// </summary>
    internal Task<OcrResult?> ReconocerTexto(string rutaImagen, string idioma, CancellationToken cancelar)
    {
        var motorOcr = _ctx.OcrEngine ?? throw new InvalidOperationException("El reconocimiento de texto no está disponible.");
        return motorOcr.ProcessImage(_ctx, rutaImagen, new OcrParams(idioma, OcrMode.Default, 180), cancelar)!;
    }

    /// <summary>Convierte una imagen editada (píxeles) en una página nueva.</summary>
    /// Con jpeg=true se guarda como foto (mucho más liviano; para páginas a color con firmas, etc.).
    public async Task<ProcessedImage> DesdeImagen(Bitmap bmp, bool jpeg = false)
    {
        var carpeta = Path.Combine(Path.GetTempPath(), "EscanerPro");
        Directory.CreateDirectory(carpeta);
        var archivo = Path.Combine(carpeta, $"pagina_{Guid.NewGuid():N}.{(jpeg ? "jpg" : "png")}");
        if (jpeg)
        {
            var codec = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
            using var p = new System.Drawing.Imaging.EncoderParameters(1);
            p.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
            using var rgb = new Bitmap(bmp.Width, bmp.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            rgb.SetResolution(bmp.HorizontalResolution, bmp.VerticalResolution);
            using (var g = Graphics.FromImage(rgb)) { g.Clear(Color.White); g.DrawImage(bmp, 0, 0, bmp.Width, bmp.Height); }
            rgb.Save(archivo, codec, p);
        }
        else bmp.Save(archivo, System.Drawing.Imaging.ImageFormat.Png);
        try
        {
            await foreach (var img in Importar(archivo)) return img;
            throw new InvalidOperationException("No se pudo leer la imagen editada.");
        }
        finally { try { File.Delete(archivo); } catch { } }
    }

    /// <summary>Abre un PDF o una imagen existente como páginas editables.</summary>
    public async IAsyncEnumerable<ProcessedImage> Importar(string ruta)
    {
        var ext = Path.GetExtension(ruta).ToLowerInvariant();
        IAsyncEnumerable<ProcessedImage> origen = ext == ".pdf"
            ? new NAPS2.Pdf.PdfImporter(_ctx).Import(ruta, new NAPS2.ImportExport.ImportParams(), default)
            : new NAPS2.ImportExport.ImageImporter(_ctx).Import(ruta, new NAPS2.ImportExport.ImportParams(), default);
        await foreach (var img in origen) yield return img;
    }

    public async IAsyncEnumerable<ProcessedImage> Escanear(AjustesEscaneo a, IntPtr ventana,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancelar = default)
    {
        var opciones = new ScanOptions
        {
            Driver = a.Driver,
            Device = a.Dispositivo,
            PaperSource = a.Origen,
            BitDepth = a.Color,
            Dpi = a.Dpi,
            PageSize = a.Tamano,
            Brightness = a.Brillo,
            Contrast = a.Contraste,
            UseNativeUI = a.MostrarInterfazDriver,
            DialogParent = ventana,
            ExcludeBlankPages = a.QuitarEnBlanco,
            AutoDeskew = a.Enderezar,
            AutoCrop = a.RecortarBordes,
            BarcodeDetectionOptions = new BarcodeDetectionOptions { DetectBarcodes = a.DetectarCodigos },
        };
        await foreach (var img in _scan.Scan(opciones, cancelar))
            yield return img;
    }

    /// <summary>Guarda las páginas y devuelve la lista de archivos creados.</summary>
    public async Task<List<string>> Guardar(IReadOnlyList<ProcessedImage> paginas, AjustesGuardado g,
        Action<string>? progreso = null, CancellationToken cancelar = default)
    {
        Directory.CreateDirectory(g.Carpeta);
        var creados = new List<string>();

        // 1. Dividir en documentos (separadores: hoja en blanco o código de barras; el separador no se guarda).
        var documentos = Separar(paginas, g.Separar);

        var pdf = new PdfExporter(_ctx);
        var parametrosPdf = new PdfExportParams
        {
            Compat = g.PdfA ? PdfCompat.PdfA2B : PdfCompat.Default,
            Metadata = new PdfMetadata { Creator = "EscanerPro", Title = g.NombreBase },
            Encryption = string.IsNullOrEmpty(g.Contrasena) ? new PdfEncryption() : new PdfEncryption
            {
                EncryptPdf = true, UserPassword = g.Contrasena, OwnerPassword = g.Contrasena,
                AllowPrinting = true, AllowFullQualityPrinting = true, AllowContentCopying = true,
                AllowContentCopyingForAccessibility = true,
            },
        };
        var ocr = g.Ocr ? new OcrParams(g.IdiomaOcr, OcrMode.Fast, 120) : null;

        for (int d = 0; d < documentos.Count; d++)
        {
            var (paginasDoc, codigo) = documentos[d];
            // Nombre: el texto del código de barras si lo hay; si no, el nombre base (+ número si hay varios documentos).
            var nombre = !string.IsNullOrWhiteSpace(codigo) ? Limpiar(codigo!)
                       : documentos.Count > 1 ? $"{g.NombreBase}_{d + 1:000}" : g.NombreBase;
            var etiqueta = documentos.Count > 1 ? $" (documento {d + 1} de {documentos.Count})" : "";

            switch (g.Formato)
            {
                case FormatoSalida.PdfUnico:
                {
                    progreso?.Invoke((g.Ocr ? "Reconociendo texto y guardando PDF…" : "Guardando PDF…") + etiqueta);
                    var ruta = RutaLibre(g.Carpeta, nombre, ".pdf");
                    await pdf.Export(ruta, paginasDoc, parametrosPdf, ocr);
                    creados.Add(ruta);
                    break;
                }
                case FormatoSalida.PdfPorPagina:
                    for (int i = 0; i < paginasDoc.Count; i++)
                    {
                        progreso?.Invoke($"{(g.Ocr ? "Reconociendo texto y guardando" : "Guardando")} página {i + 1} de {paginasDoc.Count}{etiqueta}…");
                        var ruta = RutaLibre(g.Carpeta, $"{nombre}_{i + 1:000}", ".pdf");
                        await pdf.Export(ruta, new[] { paginasDoc[i] }, parametrosPdf, ocr);
                        creados.Add(ruta);
                    }
                    break;
                case FormatoSalida.Jpg:
                case FormatoSalida.Png:
                {
                    var ext = g.Formato == FormatoSalida.Jpg ? ".jpg" : ".png";
                    var tipo = g.Formato == FormatoSalida.Jpg ? ImageFileFormat.Jpeg : ImageFileFormat.Png;
                    for (int i = 0; i < paginasDoc.Count; i++)
                    {
                        progreso?.Invoke($"Guardando imagen {i + 1} de {paginasDoc.Count}{etiqueta}…");
                        var n = paginasDoc.Count == 1 ? nombre : $"{nombre}_{i + 1:000}";
                        var ruta = RutaLibre(g.Carpeta, n, ext);
                        using var render = paginasDoc[i].Render();
                        render.Save(ruta, tipo, new ImageSaveOptions { Quality = g.CalidadJpg });
                        creados.Add(ruta);
                    }
                    break;
                }
            }
        }
        return creados;
    }

    private static List<(List<ProcessedImage> paginas, string? codigo)> Separar(IReadOnlyList<ProcessedImage> paginas, Separacion modo)
    {
        if (modo == Separacion.Ninguna) return new() { (paginas.ToList(), null) };

        var docs = new List<(List<ProcessedImage>, string?)>();
        var actual = new List<ProcessedImage>();
        string? codigo = null;
        foreach (var p in paginas)
        {
            bool esSeparador;
            string? texto = null;
            if (modo == Separacion.HojaEnBlanco) esSeparador = EsHojaEnBlanco(p);
            else
            {
                var b = p.PostProcessingData.Barcode;
                esSeparador = b.IsDetected;
                texto = b.IsPatchT ? null : b.DetectedText;
            }
            if (esSeparador)
            {
                if (actual.Count > 0) docs.Add((actual, codigo));
                actual = new List<ProcessedImage>();
                codigo = texto;   // el código de la hoja separadora nombra al documento que sigue
            }
            else actual.Add(p);
        }
        if (actual.Count > 0) docs.Add((actual, codigo));
        return docs;
    }

    /// <summary>True si la página es (casi) toda blanca. Se ignoran los bordes, donde suele haber sombras.</summary>
    public static bool EsHojaEnBlanco(ProcessedImage img)
    {
        using var render = img.Render();
        using var mini = render.PerformTransform(new ThumbnailTransform(300));
        var bmp = ((GdiImage)mini).Bitmap;
        int mx = bmp.Width / 15, my = bmp.Height / 15, oscuros = 0, total = 0;
        for (int y = my; y < bmp.Height - my; y++)
            for (int x = mx; x < bmp.Width - mx; x++)
            {
                var c = bmp.GetPixel(x, y);
                if (c.R * 0.299 + c.G * 0.587 + c.B * 0.114 < 180) oscuros++;
                total++;
            }
        return total > 0 && oscuros / (double)total < 0.004;
    }

    public static Bitmap Miniatura(ProcessedImage img, int tamano)
    {
        using var render = img.Render();
        using var mini = render.PerformTransform(new ThumbnailTransform(tamano - 8));
        var pagina = ((GdiImage)mini).Bitmap;
        // Cuadro fijo con la página centrada: así las hojas horizontales no se deforman.
        var lienzo = new Bitmap(tamano, tamano, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(lienzo);
        g.Clear(Color.Transparent);
        int x = (tamano - pagina.Width) / 2, y = (tamano - pagina.Height) / 2;
        g.FillRectangle(Brushes.Gainsboro, x + 2, y + 2, pagina.Width, pagina.Height);
        g.DrawImage(pagina, x, y, pagina.Width, pagina.Height);
        g.DrawRectangle(Pens.Silver, x, y, pagina.Width - 1, pagina.Height - 1);
        return lienzo;
    }

    private static string Limpiar(string nombre)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) nombre = nombre.Replace(c, '_');
        nombre = nombre.Trim();
        return nombre.Length > 80 ? nombre[..80] : nombre;
    }

    public static string RutaLibre(string carpeta, string nombre, string ext)
    {
        var ruta = Path.Combine(carpeta, nombre + ext);
        for (int n = 2; File.Exists(ruta); n++)
            ruta = Path.Combine(carpeta, $"{nombre} ({n}){ext}");
        return ruta;
    }

    public void Dispose() => _ctx.Dispose();
}
