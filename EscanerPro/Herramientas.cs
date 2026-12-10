using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using NAPS2.Images;
using NAPS2.Images.Gdi;
using NAPS2.Images.Transforms;

namespace EscanerPro;

/// <summary>
/// Herramientas de página (como el menú «Página» de un visor de documentos): mejorar, enderezar,
/// recortar, borrar bordes, convertir el color e invertir. Cada una devuelve una página NUEVA;
/// la original no se toca (así se puede deshacer).
/// </summary>
public static class Herramientas
{
    // ───────────────────────── Con transformaciones de NAPS2 (sin pérdida de calidad extra) ─────────────────────────

    public static ProcessedImage MejorarAutomaticamente(ProcessedImage p) =>
        p.Clone().WithTransform(new CorrectionTransform(CorrectionMode.Document), true);

    public static ProcessedImage EscalaDeGrises(ProcessedImage p) => p.Clone().WithTransform(new GrayscaleTransform(), true);

    public static ProcessedImage BlancoYNegro(ProcessedImage p) => p.Clone().WithTransform(new BlackWhiteTransform(0), true);

    public static ProcessedImage Girar(ProcessedImage p, double grados) => p.Clone().WithTransform(new RotationTransform(grados), true);

    /// <summary>Brillo, contraste y nitidez en la escala de NAPS2 (-1000..1000).</summary>
    public static ProcessedImage Ajustar(ProcessedImage p, int brillo, int contraste, int nitidez)
    {
        var r = p.Clone();
        if (brillo != 0) r = r.WithTransform(new BrightnessTransform(brillo), true);
        if (contraste != 0) r = r.WithTransform(new TrueContrastTransform(contraste), true);
        if (nitidez != 0) r = r.WithTransform(new SharpenTransform(nitidez), true);
        return r;
    }

    /// <summary>Recorta un rectángulo dado en proporciones (0..1) de la página.</summary>
    public static ProcessedImage Recortar(ProcessedImage p, RectangleF prop)
    {
        var (w, h) = Tamano(p);
        int izq = (int)(prop.Left * w), arr = (int)(prop.Top * h);
        int der = (int)((1 - prop.Right) * w), aba = (int)((1 - prop.Bottom) * h);
        return p.Clone().WithTransform(new CropTransform(Math.Max(izq, 0), Math.Max(der, 0), Math.Max(arr, 0), Math.Max(aba, 0), w, h), true);
    }

    /// <summary>Recorta los márgenes vacíos dejando un borde pequeño alrededor del contenido.</summary>
    public static ProcessedImage? RecortarAlContenido(ProcessedImage p)
    {
        using var render = p.Render();
        var bmp = ((GdiImage)render).Bitmap;
        var caja = CajaDelContenido(bmp);
        if (caja == null) return null;
        var c = caja.Value;
        int margen = (int)(Math.Min(bmp.Width, bmp.Height) * 0.02);
        c.Inflate(margen, margen);
        c.Intersect(new Rectangle(0, 0, bmp.Width, bmp.Height));
        if (c.Width >= bmp.Width * 0.97 && c.Height >= bmp.Height * 0.97) return null;   // no hay nada que recortar
        return Recortar(p, new RectangleF((float)c.Left / bmp.Width, (float)c.Top / bmp.Height, (float)c.Width / bmp.Width, (float)c.Height / bmp.Height));
    }

    // ───────────────────────── Enderezar automáticamente ─────────────────────────

    /// <summary>Calcula cuánto está torcida la página (en grados) por las líneas de texto. null si no se puede.</summary>
    public static double? AnguloTorcido(ProcessedImage p)
    {
        using var render = p.Render();
        using var mini = render.PerformTransform(new ThumbnailTransform(1000));
        var bmp = ((GdiImage)mini).Bitmap;
        var puntos = PixelesOscuros(bmp, 140, out _);
        if (puntos.Count < 200) return null;

        double Puntaje(double grados)
        {
            double a = grados * Math.PI / 180, s = Math.Sin(a), c = Math.Cos(a);
            var filas = new Dictionary<int, int>();
            foreach (var (x, y) in puntos)
            {
                int f = (int)Math.Round(y * c - x * s);
                filas[f] = filas.TryGetValue(f, out var n) ? n + 1 : 1;
            }
            double suma = 0;
            foreach (var n in filas.Values) suma += (double)n * n;
            return suma;
        }

        double mejor = 0, mejorPuntaje = double.MinValue;
        for (double g = -10; g <= 10.001; g += 0.5)
        {
            var sc = Puntaje(g);
            if (sc > mejorPuntaje) { mejorPuntaje = sc; mejor = g; }
        }
        double centro = mejor;
        for (double g = centro - 0.5; g <= centro + 0.501; g += 0.05)
        {
            var sc = Puntaje(g);
            if (sc > mejorPuntaje) { mejorPuntaje = sc; mejor = g; }
        }
        return mejor;
    }

    /// <summary>Endereza la página. Devuelve null si ya está derecha.</summary>
    public static ProcessedImage? EnderezarAutomaticamente(ProcessedImage p)
    {
        var angulo = AnguloTorcido(p);
        if (angulo == null || Math.Abs(angulo.Value) < 0.1) return null;
        return Girar(p, -angulo.Value);   // se gira al revés de lo torcido
    }

    // ───────────────────────── Páginas al revés ─────────────────────────

    /// <summary>
    /// ¿La página está al revés (180°)? Lee el texto con Tesseract en las dos posiciones y compara cuánto
    /// texto confiable sale en cada una. Devuelve null si no hay texto suficiente para decidir
    /// (fotos, hojas en blanco): en ese caso no se toca la página.
    /// </summary>
    public static bool? EstaAlReves(ProcessedImage p, string idioma)
    {
        using var mini = Vista(p, 1400);
        double derecha = PuntajeTexto(mini, idioma);
        mini.RotateFlip(RotateFlipType.Rotate180FlipNone);
        double reves = PuntajeTexto(mini, idioma);
        if (Math.Max(derecha, reves) < 40) return null;            // casi sin texto: no se sabe
        if (reves > derecha * 1.6) return true;
        if (derecha > reves * 1.6) return false;
        return null;
    }

    /// <summary>Suma de (confianza × letras) de las palabras que Tesseract reconoce con seguridad.</summary>
    private static double PuntajeTexto(Bitmap img, string idioma)
    {
        var baseDir = AppContext.BaseDirectory;
        var exe = Path.Combine(baseDir, Environment.Is64BitProcess ? "_win64" : "_win32", "tesseract.exe");
        if (!File.Exists(exe)) exe = Path.Combine(baseDir, "_win64", "tesseract.exe");
        var tmp = Path.Combine(Path.GetTempPath(), "EscanerPro");
        Directory.CreateDirectory(tmp);
        var png = Path.Combine(tmp, $"orient_{Guid.NewGuid():N}.png");
        img.Save(png, ImageFormat.Png);
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            };
            foreach (var a in new[] { png, "stdout", "-l", idioma, "--tessdata-dir", Path.Combine(baseDir, "tessdata"), "--psm", "3", "-c", "tessedit_create_tsv=1" })
                psi.ArgumentList.Add(a);
            using var proc = System.Diagnostics.Process.Start(psi)!;
            _ = proc.StandardError.ReadToEndAsync();
            var salida = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(60000)) { try { proc.Kill(); } catch { } return 0; }
            double total = 0;
            foreach (var linea in salida.Split('\n').Skip(1))
            {
                var c = linea.TrimEnd('\r').Split('\t');
                if (c.Length < 12) continue;
                if (!double.TryParse(c[10], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var conf) || conf < 60) continue;
                int letras = c[11].Count(char.IsLetterOrDigit);
                if (letras >= 3) total += conf / 100.0 * letras;
            }
            return total;
        }
        finally { try { File.Delete(png); } catch { } }
    }

    // ───────────────────────── Editando los píxeles (se reimporta la imagen) ─────────────────────────

    /// <summary>Pinta de blanco las franjas oscuras pegadas a los bordes (sombras del escáner).</summary>
    public static async Task<ProcessedImage?> BorrarBordes(Motor motor, ProcessedImage p)
    {
        using var render = p.Render();
        var (bmp, dpiX, dpiY) = Copia(render);
        using (bmp)
        {
            var datos = Leer(bmp);
            int w = bmp.Width, h = bmp.Height;
            // Relleno desde los bordes: se borra todo lo oscuro que esté conectado al borde de la hoja
            // (sombras rectas o torcidas), pero solo dentro de una franja del 12 % para no tocar el contenido.
            int fx = w * 12 / 100, fy = h * 12 / 100;
            bool EnFranja(int x, int y) => x < fx || x >= w - fx || y < fy || y >= h - fy;
            var borrar = new bool[w * h];
            var cola = new Queue<int>();
            void Sembrar(int x, int y)
            {
                int i = y * w + x;
                if (!borrar[i] && Lum(datos, w, x, y) < 120) { borrar[i] = true; cola.Enqueue(i); }
            }
            for (int x = 0; x < w; x++) { Sembrar(x, 0); Sembrar(x, h - 1); }
            for (int y = 0; y < h; y++) { Sembrar(0, y); Sembrar(w - 1, y); }
            if (cola.Count == 0) return null;
            int total = 0;
            while (cola.Count > 0)
            {
                int i = cola.Dequeue(), x = i % w, y = i / w;
                total++;
                if (x > 0 && EnFranja(x - 1, y)) Sembrar(x - 1, y);
                if (x < w - 1 && EnFranja(x + 1, y)) Sembrar(x + 1, y);
                if (y > 0 && EnFranja(x, y - 1)) Sembrar(x, y - 1);
                if (y < h - 1 && EnFranja(x, y + 1)) Sembrar(x, y + 1);
            }
            if (total < (w + h) / 4) return null;   // solo unos puntos sueltos: no hay borde que borrar
            // Se pinta de blanco lo marcado y un par de píxeles alrededor (el borde gris del antialias).
            int extra = Math.Max(2, Math.Min(w, h) / 300);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (!borrar[y * w + x]) continue;
                    for (int yy = Math.Max(0, y - extra); yy <= Math.Min(h - 1, y + extra); yy++)
                        for (int xx = Math.Max(0, x - extra); xx <= Math.Min(w - 1, x + extra); xx++)
                        {
                            int j = (yy * w + xx) * 4;
                            datos[j] = datos[j + 1] = datos[j + 2] = 255;
                        }
                }
            Escribir(bmp, datos);
            bmp.SetResolution(dpiX, dpiY);
            return await motor.DesdeImagen(bmp);
        }
    }

    public static async Task<ProcessedImage> InvertirColores(Motor motor, ProcessedImage p)
    {
        using var render = p.Render();
        var (bmp, dpiX, dpiY) = Copia(render);
        using (bmp)
        {
            var datos = Leer(bmp);
            for (int i = 0; i < datos.Length; i += 4) { datos[i] = (byte)(255 - datos[i]); datos[i + 1] = (byte)(255 - datos[i + 1]); datos[i + 2] = (byte)(255 - datos[i + 2]); }
            Escribir(bmp, datos);
            bmp.SetResolution(dpiX, dpiY);
            return await motor.DesdeImagen(bmp);
        }
    }

    // ───────────────────────── Utilidades ─────────────────────────

    /// <summary>Imagen reducida de la página (con transformaciones extra opcionales) para vistas previas.</summary>
    public static Bitmap Vista(ProcessedImage p, int max, params Transform[] extra)
    {
        var t = p.Clone().WithTransform(new ThumbnailTransform(max), true);
        foreach (var x in extra) t = t.WithTransform(x, true);
        using (t)
        {
            using var r = t.Render();
            return new Bitmap(((GdiImage)r).Bitmap);
        }
    }

    /// <summary>Gira una imagen de vista previa (fondo blanco) para enderezar a mano.</summary>
    public static Bitmap GirarVista(Bitmap origen, double grados)
    {
        var b = new Bitmap(origen.Width, origen.Height);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.White);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TranslateTransform(origen.Width / 2f, origen.Height / 2f);
        g.RotateTransform((float)grados);
        g.TranslateTransform(-origen.Width / 2f, -origen.Height / 2f);
        g.DrawImage(origen, 0, 0, origen.Width, origen.Height);
        g.ResetTransform();
        using var guia = new Pen(Color.FromArgb(90, 0, 120, 255));   // cuadrícula para ver si queda derecho
        for (int y = 0; y < b.Height; y += 40) g.DrawLine(guia, 0, y, b.Width, y);
        return b;
    }

    private static (int, int) Tamano(ProcessedImage p)
    {
        using var r = p.Render();
        return (r.Width, r.Height);
    }

    /// <summary>Aplica un filtro prestablecido (Auto, Sin sombras, Color mágico…) a la página a resolución completa.</summary>
    public static async Task<ProcessedImage> AplicarFiltro(Motor motor, ProcessedImage p, FiltroDoc filtro)
    {
        Bitmap bmp; float dpiX, dpiY;
        using (var render = p.Render()) (bmp, dpiX, dpiY) = Copia(render);
        using (bmp)
        using (var filtrada = await Task.Run(() => Filtros.Aplicar(bmp, filtro)))
        {
            filtrada.SetResolution(dpiX, dpiY);
            return await motor.DesdeImagen(filtrada, jpeg: !Filtros.EsBinario(filtro));
        }
    }

    /// <summary>Estampa las firmas, textos y marcas en la imagen de la página (al guardar o antes de girarla).</summary>
    public static async Task<ProcessedImage> EstamparAnotaciones(Motor motor, ProcessedImage p, CapaAnotaciones capa)
    {
        Bitmap bmp; float dpiX, dpiY;
        using (var render = p.Render()) (bmp, dpiX, dpiY) = Copia(render);
        using (bmp)
        {
            capa.Estampar(bmp);
            bmp.SetResolution(dpiX, dpiY);
            return await motor.DesdeImagen(bmp, jpeg: true);
        }
    }

    private static (Bitmap, float, float) Copia(IMemoryImage render)
    {
        var origen = ((GdiImage)render).Bitmap;
        var bmp = new Bitmap(origen.Width, origen.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.DrawImage(origen, 0, 0, origen.Width, origen.Height);
        float dx = render.HorizontalResolution > 0 ? render.HorizontalResolution : 200;
        float dy = render.VerticalResolution > 0 ? render.VerticalResolution : dx;
        return (bmp, dx, dy);
    }

    private static byte[] Leer(Bitmap bmp)
    {
        var d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var datos = new byte[bmp.Width * bmp.Height * 4];
        for (int y = 0; y < bmp.Height; y++)
            System.Runtime.InteropServices.Marshal.Copy(d.Scan0 + y * d.Stride, datos, y * bmp.Width * 4, bmp.Width * 4);
        bmp.UnlockBits(d);
        return datos;
    }

    private static void Escribir(Bitmap bmp, byte[] datos)
    {
        var d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (int y = 0; y < bmp.Height; y++)
            System.Runtime.InteropServices.Marshal.Copy(datos, y * bmp.Width * 4, d.Scan0 + y * d.Stride, bmp.Width * 4);
        bmp.UnlockBits(d);
    }

    private static int Lum(byte[] d, int w, int x, int y)
    {
        int i = (y * w + x) * 4;
        return (d[i] * 114 + d[i + 1] * 587 + d[i + 2] * 299) / 1000;
    }

    private static List<(int, int)> PixelesOscuros(Bitmap origen, int umbral, out Size tam)
    {
        using var bmp = new Bitmap(origen.Width, origen.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.DrawImage(origen, 0, 0, origen.Width, origen.Height);
        var d = Leer(bmp);
        int w = bmp.Width, h = bmp.Height, mx = w / 20, my = h / 20;
        tam = new Size(w, h);
        var lista = new List<(int, int)>();
        for (int y = my; y < h - my; y++)
            for (int x = mx; x < w - mx; x++)
                if (Lum(d, w, x, y) < umbral) lista.Add((x, y));
        return lista;
    }

    private static Rectangle? CajaDelContenido(Bitmap origen)
    {
        using var bmp = new Bitmap(origen.Width, origen.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.DrawImage(origen, 0, 0, origen.Width, origen.Height);
        var d = Leer(bmp);
        int w = bmp.Width, h = bmp.Height, mx = w / 50, my = h / 50;   // se ignora una franja del borde (sombras)
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = my; y < h - my; y++)
            for (int x = mx; x < w - mx; x++)
                if (Lum(d, w, x, y) < 190)
                {
                    if (x < x0) x0 = x; if (x > x1) x1 = x;
                    if (y < y0) y0 = y; if (y > y1) y1 = y;
                }
        return x1 < 0 ? null : Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
    }
}

// ───────────────────────── Ventanas de las herramientas manuales ─────────────────────────

/// <summary>Recortar a mano: se arrastra un rectángulo sobre la página.</summary>
public sealed class DialogoRecorte : Form
{
    private readonly Bitmap _imagen;
    private Rectangle _area;              // en coordenadas del control
    private Point _inicio;
    private bool _arrastrando;
    private readonly Panel lienzo = new DoblePanel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(60, 64, 70), Cursor = Cursors.Cross };

    public RectangleF Seleccion { get; private set; }

    public DialogoRecorte(Bitmap imagen)
    {
        _imagen = imagen;
        Text = "Recortar página";
        Size = new Size(760, 900);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.5f);
        var ayuda = new Label { Dock = DockStyle.Top, Height = 34, Text = "Arrastra para marcar la parte de la hoja que quieres conservar.", TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0) };
        var botones = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var ok = new Button { Text = "Recortar", DialogResult = DialogResult.OK, AutoSize = true, Enabled = false };
        var cancelar = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, AutoSize = true };
        botones.Controls.Add(cancelar);
        botones.Controls.Add(ok);
        AcceptButton = ok; CancelButton = cancelar;
        Controls.Add(lienzo); Controls.Add(botones); Controls.Add(ayuda);

        lienzo.Paint += (_, e) =>
        {
            var r = Destino();
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(_imagen, r);
            if (_area.Width > 2 && _area.Height > 2)
            {
                using var velo = new SolidBrush(Color.FromArgb(120, 0, 0, 0));
                using var fuera = new Region(r);
                fuera.Exclude(_area);
                e.Graphics.FillRegion(velo, fuera);
                using var borde = new Pen(Color.FromArgb(0, 150, 255), 2) { DashStyle = DashStyle.Dash };
                e.Graphics.DrawRectangle(borde, _area);
            }
        };
        lienzo.Resize += (_, _) => { _area = Rectangle.Empty; ok.Enabled = false; lienzo.Invalidate(); };
        lienzo.MouseDown += (_, e) => { _inicio = e.Location; _arrastrando = true; };
        lienzo.MouseMove += (_, e) =>
        {
            if (!_arrastrando) return;
            var r = Destino();
            var a = Rectangle.FromLTRB(Math.Min(_inicio.X, e.X), Math.Min(_inicio.Y, e.Y), Math.Max(_inicio.X, e.X), Math.Max(_inicio.Y, e.Y));
            a.Intersect(r);
            _area = a;
            lienzo.Invalidate();
        };
        lienzo.MouseUp += (_, _) =>
        {
            _arrastrando = false;
            var r = Destino();
            ok.Enabled = _area.Width > 10 && _area.Height > 10;
            if (ok.Enabled)
                Seleccion = new RectangleF((float)(_area.X - r.X) / r.Width, (float)(_area.Y - r.Y) / r.Height, (float)_area.Width / r.Width, (float)_area.Height / r.Height);
        };
    }

    private Rectangle Destino()
    {
        var c = lienzo.ClientSize;
        double k = Math.Min((c.Width - 20.0) / _imagen.Width, (c.Height - 20.0) / _imagen.Height);
        int w = (int)(_imagen.Width * k), h = (int)(_imagen.Height * k);
        return new Rectangle((c.Width - w) / 2, (c.Height - h) / 2, w, h);
    }

    private sealed class DoblePanel : Panel { public DoblePanel() { DoubleBuffered = true; ResizeRedraw = true; } }
}

/// <summary>Enderezar a mano o ajustar brillo/contraste/nitidez, con vista previa.</summary>
public sealed class DialogoAjuste : Form
{
    public int Valor1 => _barras[0].Value;
    public int Valor2 => _barras.Length > 1 ? _barras[1].Value : 0;
    public int Valor3 => _barras.Length > 2 ? _barras[2].Value : 0;

    private readonly TrackBar[] _barras;
    public void Establecer(int i, int valor) => _barras[i].Value = Math.Clamp(valor, _barras[i].Minimum, _barras[i].Maximum);
    private readonly PictureBox vista = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(60, 64, 70) };
    private readonly System.Windows.Forms.Timer _espera = new() { Interval = 150 };

    /// <param name="previa">Genera la imagen de vista previa con los valores actuales (Valor1..3).</param>
    public DialogoAjuste(string titulo, (string nombre, int min, int max, Func<int, string> formato)[] controles, Func<DialogoAjuste, Image> previa)
    {
        Text = titulo;
        Size = new Size(720, 880);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.5f);
        var tabla = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 3, AutoSize = true, Padding = new Padding(10, 6, 10, 0) };
        tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        tabla.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
        _barras = new TrackBar[controles.Length];
        for (int i = 0; i < controles.Length; i++)
        {
            var (nombre, min, max, formato) = controles[i];
            var barra = new TrackBar { Minimum = min, Maximum = max, Value = 0, TickStyle = TickStyle.None, Dock = DockStyle.Fill, AutoSize = false, Height = 30, SmallChange = 1, LargeChange = Math.Max(1, (max - min) / 20) };
            var valor = new Label { Text = formato(0), AutoSize = true, Anchor = AnchorStyles.Left };
            barra.ValueChanged += (_, _) => { valor.Text = formato(barra.Value); _espera.Stop(); _espera.Start(); };
            tabla.Controls.Add(new Label { Text = nombre, AutoSize = true, Anchor = AnchorStyles.Left }, 0, i);
            tabla.Controls.Add(barra, 1, i);
            tabla.Controls.Add(valor, 2, i);
            _barras[i] = barra;
        }
        var botones = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var ok = new Button { Text = "Aplicar", DialogResult = DialogResult.OK, AutoSize = true };
        var cancelar = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, AutoSize = true };
        var reiniciar = new Button { Text = "Restablecer", AutoSize = true };
        reiniciar.Click += (_, _) => { foreach (var b in _barras) b.Value = 0; };
        botones.Controls.AddRange(new Control[] { cancelar, ok, reiniciar });
        AcceptButton = ok; CancelButton = cancelar;
        Controls.Add(vista); Controls.Add(tabla); Controls.Add(botones);

        void Actualizar()
        {
            var vieja = vista.Image;
            try { vista.Image = previa(this); } catch { }
            vieja?.Dispose();
        }
        _espera.Tick += (_, _) => { _espera.Stop(); Actualizar(); };
        Shown += (_, _) => Actualizar();
        FormClosed += (_, _) => vista.Image?.Dispose();
    }
}
