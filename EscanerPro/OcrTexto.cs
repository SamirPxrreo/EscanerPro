using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using NAPS2.Images;
using NAPS2.Images.Gdi;
using NAPS2.Ocr;

namespace EscanerPro;

/// <summary>Una palabra reconocida. La caja está en proporción de la página (0 a 1).</summary>
public sealed class PalabraOcr
{
    public string Texto { get; init; } = "";
    public RectangleF Caja { get; init; }
    /// <summary>Índice de la línea a la que pertenece (en <see cref="TextoPagina.Lineas"/>).</summary>
    public int Linea { get; internal set; }
    /// <summary>Posición de la palabra en el orden de lectura de toda la página.</summary>
    public int Indice { get; internal set; }
}

/// <summary>Una línea reconocida, con sus palabras y el estilo estimado del texto original.</summary>
public sealed class LineaOcr
{
    public List<PalabraOcr> Palabras { get; } = new();
    /// <summary>Caja de la línea (unión de sus palabras), en proporción de la página.</summary>
    public RectangleF Caja { get; init; }
    /// <summary>Altura de la línea base (donde «se apoyan» las letras), en proporción de la página.</summary>
    public float LineaBase { get; set; }
    /// <summary>Dónde empieza la tinta de la línea (borde izquierdo), en proporción del ancho.</summary>
    public float InicioX { get; set; }
    /// <summary>Tamaño de letra (cuerpo, «em») como proporción del alto de la página.</summary>
    public float TamFuente { get; set; } = 0.016f;
    public Color ColorTexto { get; set; } = Color.Black;
    public Color ColorFondo { get; set; } = Color.White;
    public bool Negrita { get; set; }
    /// <summary>Familia más parecida: «Arial» (sin serifa, por defecto) o «Times New Roman».</summary>
    public string Fuente { get; set; } = "Arial";
    public bool ConSerifa => Fuente != "Arial";
    public string Texto => string.Join(" ", Palabras.Select(p => p.Texto));
}

/// <summary>El texto reconocido de una página (se guarda en su <see cref="CapaAnotaciones.Texto"/>).</summary>
public sealed class TextoPagina
{
    public List<LineaOcr> Lineas { get; } = new();
    /// <summary>Tamaño en píxeles de la imagen reconocida.</summary>
    public int AnchoPx { get; init; }
    public int AltoPx { get; init; }
    public string Idioma { get; init; } = "";
    public TimeSpan Duracion { get; internal set; }

    private List<PalabraOcr>? _planas;

    /// <summary>Todas las palabras en orden de lectura (línea por línea).</summary>
    public IReadOnlyList<PalabraOcr> Palabras
    {
        get
        {
            if (_planas == null)
            {
                _planas = new List<PalabraOcr>();
                for (int l = 0; l < Lineas.Count; l++)
                    foreach (var p in Lineas[l].Palabras) { p.Linea = l; p.Indice = _planas.Count; _planas.Add(p); }
            }
            return _planas;
        }
    }

    /// <summary>Texto de las palabras desde..hasta (índices de <see cref="Palabras"/>): líneas separadas por saltos de línea.</summary>
    public string Extraer(int desde, int hasta)
    {
        var p = Palabras;
        if (p.Count == 0) return "";
        desde = Math.Clamp(desde, 0, p.Count - 1); hasta = Math.Clamp(hasta, 0, p.Count - 1);
        if (desde > hasta) (desde, hasta) = (hasta, desde);
        var sb = new System.Text.StringBuilder();
        for (int i = desde; i <= hasta; i++)
        {
            if (i > desde) sb.Append(p[i].Linea != p[i - 1].Linea ? Environment.NewLine : " ");
            sb.Append(p[i].Texto);
        }
        return sb.ToString();
    }

    public string TextoCompleto => Extraer(0, int.MaxValue);
}

/// <summary>
/// Reconocimiento de texto con posición (para seleccionar/copiar y para «Editar texto»): corre Tesseract
/// sobre la página y estima, por línea, el tamaño, color, fondo, negrita y tipo de letra.
/// </summary>
public static class OcrTexto
{
    public static async Task<TextoPagina> Reconocer(Motor motor, ProcessedImage imagen, string idioma, CancellationToken ct)
    {
        var reloj = Stopwatch.StartNew();
        var carpeta = Path.Combine(Path.GetTempPath(), "EscanerPro");
        Directory.CreateDirectory(carpeta);
        var ruta = Path.Combine(carpeta, $"ocr_{Guid.NewGuid():N}.png");
        var img = await Task.Run(() =>
        {
            using var render = imagen.Render();
            var origen = ((GdiImage)render).Bitmap;
            using var bmp = new Bitmap(origen.Width, origen.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.White); g.DrawImage(origen, 0, 0, origen.Width, origen.Height); }
            bmp.Save(ruta, ImageFormat.Png);
            return Pixeles.De(bmp);
        }, ct);
        try
        {
            var res = await motor.ReconocerTexto(ruta, idioma, ct);
            ct.ThrowIfCancellationRequested();
            var t = await Task.Run(() => Construir(res, img, idioma), ct);
            t.Duracion = reloj.Elapsed;
            return t;
        }
        finally { try { File.Delete(ruta); } catch { } }
    }

    // ───────────── Construcción ─────────────

    internal sealed class Pixeles
    {
        public byte[] Px = Array.Empty<byte>();   // BGRA
        public int W, H;
        public static Pixeles De(Bitmap b)
        {
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var px = new byte[b.Width * b.Height * 4];
            for (int y = 0; y < b.Height; y++) Marshal.Copy(d.Scan0 + y * d.Stride, px, y * b.Width * 4, b.Width * 4);
            b.UnlockBits(d);
            return new Pixeles { Px = px, W = b.Width, H = b.Height };
        }
    }

    internal static TextoPagina Construir(OcrResult? res, Pixeles img, string idioma)
    {
        var t = new TextoPagina { AnchoPx = img.W, AltoPx = img.H, Idioma = idioma };
        if (res == null) return t;
        var (_, _, pw, ph) = res.PageBounds;
        float ex = pw > 0 ? img.W / (float)pw : 1f, ey = ph > 0 ? img.H / (float)ph : 1f;
        RectangleF APx((int x, int y, int w, int h) b) => new(b.x * ex, b.y * ey, b.w * ex, b.h * ey);

        foreach (var linea in res.Lines)
        {
            var hijos = linea.Children is { Count: > 0 } c ? c.ToList()
                : res.Words.Where(w => APx(linea.Bounds).Contains(Centro(APx(w.Bounds)))).ToList();
            var palabras = hijos.Where(w => !string.IsNullOrWhiteSpace(w.Text) && w.Bounds.Item3 > 0 && w.Bounds.Item4 > 0).ToList();
            if (palabras.Count == 0) continue;
            var cajasPx = palabras.Select(w => APx(w.Bounds)).ToList();
            var union = cajasPx.Aggregate(RectangleF.Union);
            var l = new LineaOcr { Caja = Normalizar(union, img) };
            for (int i = 0; i < palabras.Count; i++)
                l.Palabras.Add(new PalabraOcr { Texto = palabras[i].Text.Trim(), Caja = Normalizar(cajasPx[i], img) });
            try { EstimarEstilo(l, Rectangle.Round(union), cajasPx, img); }
            catch (Exception ex2) { Debug.WriteLine("Estilo OCR: " + ex2.Message); }
            t.Lineas.Add(l);
        }
        _ = t.Palabras; // indexa
        return t;
    }

    private static PointF Centro(RectangleF r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
    private static RectangleF Normalizar(RectangleF r, Pixeles img) => new(r.X / img.W, r.Y / img.H, r.Width / img.W, r.Height / img.H);

    // ───────────── Estilo de la línea ─────────────

    private static readonly (string familia, FontStyle estilo, float sesgo)[] Candidatas =
    {
        ("Arial", FontStyle.Regular, 0f),
        ("Arial", FontStyle.Bold, 0.015f),
        ("Times New Roman", FontStyle.Regular, 0.025f),
        ("Times New Roman", FontStyle.Bold, 0.04f),
    };

    /// <summary>Solo para pruebas: recibe el detalle de la comparación de letras.</summary>
    internal static Action<string>? Depuracion;

    private static void EstimarEstilo(LineaOcr l, Rectangle b, List<RectangleF> cajasPx, Pixeles img)
    {
        Depuracion?.Invoke($"  «{l.Texto}»");
        b.Intersect(new Rectangle(0, 0, img.W, img.H));
        float H = img.H;
        l.LineaBase = (b.Bottom - b.Height * 0.2f) / H;
        l.InicioX = b.X / (float)img.W;
        l.TamFuente = Math.Max(4, b.Height / 1.15f) / H;
        if (b.Width < 3 || b.Height < 3) return;

        // 1. Fondo: mediana de un anillo alrededor de la línea (el texto vecino es minoría).
        int m = Math.Max(2, b.Height / 3);
        var anillo = Rectangle.Inflate(b, m, m);
        anillo.Intersect(new Rectangle(0, 0, img.W, img.H));
        var fr = new List<byte>(); var fg = new List<byte>(); var fb = new List<byte>();
        int paso = Math.Max(1, (int)Math.Sqrt(anillo.Width * (double)anillo.Height / 8000));
        for (int y = anillo.Top; y < anillo.Bottom; y += paso)
            for (int x = anillo.Left; x < anillo.Right; x += paso)
            {
                if (b.Contains(x, y)) continue;
                int i = (y * img.W + x) * 4;
                fb.Add(img.Px[i]); fg.Add(img.Px[i + 1]); fr.Add(img.Px[i + 2]);
            }
        Color fondo = fr.Count > 10 ? Color.FromArgb(Mediana(fr), Mediana(fg), Mediana(fb)) : Color.White;
        l.ColorFondo = fondo;

        // 2. Tinta: distancia de color al fondo, normalizada con el percentil 98.
        int w = b.Width, h = b.Height;
        var dist = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = ((b.Y + y) * img.W + b.X + x) * 4;
                float dr = img.Px[i + 2] - fondo.R, dg = img.Px[i + 1] - fondo.G, db = img.Px[i] - fondo.B;
                dist[y * w + x] = MathF.Sqrt((dr * dr + dg * dg + db * db) / 3f);
            }
        float p98 = Percentil(dist, 0.98f);
        if (p98 < 25) return; // sin contraste: se deja lo estimado por la caja
        var tinta = new float[w * h];
        var tr = new List<byte>(); var tg = new List<byte>(); var tb = new List<byte>();
        for (int k = 0; k < tinta.Length; k++)
        {
            float v = dist[k] / p98;
            tinta[k] = Math.Clamp((v - 0.25f) / 0.5f, 0, 1);
            if (v >= 0.7f)
            {
                int i = ((b.Y + k / w) * img.W + b.X + k % w) * 4;
                tb.Add(img.Px[i]); tg.Add(img.Px[i + 1]); tr.Add(img.Px[i + 2]);
            }
        }
        if (tr.Count > 0) l.ColorTexto = Color.FromArgb(Mediana(tr), Mediana(tg), Mediana(tb));

        var perfil = Perfil(tinta, w, h);
        if (perfil == null) return;
        var (arriba, baseFila, izq, der, abajo) = perfil.Value;
        int asc = baseFila - arriba + 1;
        l.LineaBase = (b.Y + baseFila + 1) / H;
        l.InicioX = (b.X + izq) / (float)img.W;
        if (asc < 3) return;

        // 3. Tipo de letra y negrita: se dibujan las mismas palabras con cada candidata y se compara la
        //    forma palabra por palabra (alineadas en la línea base), además de si el ancho total cuadra
        //    con la altura de las letras. Se usan hasta 10 palabras de 2 o más caracteres.
        float escala = 30f / asc;
        int oh = abajo - arriba + 1, th = Math.Max(4, (int)(oh * escala));
        var muestras = new List<(int k, int oIzq, int ow, float[] original, int tw)>();
        for (int k = 0; k < l.Palabras.Count && muestras.Count < 10; k++)
        {
            if (l.Palabras[k].Texto.Length < 2) continue;
            int wx0 = Math.Max(0, (int)cajasPx[k].Left - b.X), wx1 = Math.Min(w - 1, (int)Math.Ceiling(cajasPx[k].Right) - b.X);
            int oIzq = -1, oDer = -1;
            for (int x = wx0; x <= wx1; x++)
                for (int y = arriba; y <= abajo; y++)
                    if (tinta[y * w + x] > 0.5f) { if (oIzq < 0) oIzq = x; oDer = x; break; }
            if (oIzq < 0 || oDer - oIzq < 2) continue;
            int ow = oDer - oIzq + 1, tw = Math.Max(4, (int)(ow * escala));
            var o = Remuestrear(tinta, w, oIzq, arriba, ow, oh, tw, th);
            Suavizar(o, tw, th);
            muestras.Add((k, oIzq, ow, o, tw));
        }
        if (muestras.Count == 0) { l.TamFuente = asc / 0.72f / H; return; }
        var lineaMuestra = string.Join(" ", muestras.Select(m2 => l.Palabras[m2.k].Texto));

        float emAlto = asc / 0.72f, mejorPuntaje = float.MinValue;
        foreach (var (familia, estilo, sesgo) in Candidatas)
        {
            const float em0 = 48f;
            // Altura de las letras de esta candidata con este mismo texto (misma medición que el original).
            var r = Dibujar(lineaMuestra, familia, estilo, em0, out int rw, out int rh, out _);
            if (r == null) continue;
            var pr = Perfil(r, rw, rh);
            if (pr == null) continue;
            int rAsc = pr.Value.baseFila - pr.Value.arriba + 1;
            if (rAsc < 3) continue;
            float k2 = rAsc / (float)asc;              // píxeles de la candidata por píxel del original
            float emH = em0 / k2;                      // tamaño según la altura de las letras
            double diceSuma = 0, peso = 0, anchoO = 0, anchoC = 0;
            foreach (var (k, _, ow, original, tw) in muestras)
            {
                var p = Dibujar(l.Palabras[k].Texto, familia, estilo, em0, out int pw, out int ph, out float baseY);
                if (p == null) continue;
                var pp = Perfil(p, pw, ph);
                if (pp == null) continue;
                int cIzq = pp.Value.izq, cw = pp.Value.der - pp.Value.izq + 1;
                int cArriba = (int)MathF.Round(baseY - (baseFila + 1 - arriba) * k2);
                int ch = Math.Max(1, (int)MathF.Round(oh * k2));
                var c = Remuestrear(p, pw, cIzq, cArriba, cw, ch, tw, th);
                Suavizar(c, tw, th);
                diceSuma += Dice(original, c) * ow; peso += ow;
                anchoO += ow; anchoC += cw;
            }
            if (peso <= 0 || anchoC <= 0) continue;
            float dice = (float)(diceSuma / peso);
            float emW = (float)(em0 * anchoO / anchoC);  // tamaño según el ancho de las palabras
            float desajuste = MathF.Abs(MathF.Log(emW / emH));
            float puntaje = dice - 0.6f * desajuste - sesgo;
            Depuracion?.Invoke($"    {familia,-16}{estilo,-8} dice={dice:F3} emH={emH:F1} emW={emW:F1} puntaje={puntaje:F3}");
            if (puntaje > mejorPuntaje)
            {
                mejorPuntaje = puntaje;
                l.Fuente = familia;
                l.Negrita = estilo.HasFlag(FontStyle.Bold);
                emAlto = desajuste < 0.2f ? MathF.Sqrt(emH * emW) : emH;
            }
        }
        l.TamFuente = emAlto / H;
    }

    /// <summary>
    /// Filas/columnas con tinta: arriba (tope de mayúsculas/ascendentes), línea base, izquierda, derecha y
    /// abajo (incluye descendentes). Null si no hay tinta.
    /// </summary>
    private static (int arriba, int baseFila, int izq, int der, int abajo)? Perfil(float[] tinta, int w, int h)
    {
        var filas = new int[h];
        int izq = w, der = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (tinta[y * w + x] > 0.5f) { filas[y]++; if (x < izq) izq = x; if (x > der) der = x; }
        int max = filas.Max();
        if (max == 0) return null;
        int arriba = Array.FindIndex(filas, n => n > 0 && n >= Math.Max(1, max * 0.04f));
        int abajo = Array.FindLastIndex(filas, n => n > 0 && n >= Math.Max(1, max * 0.04f));
        int baseFila = Array.FindLastIndex(filas, n => n >= max * 0.3f);
        if (arriba < 0 || baseFila < arriba) return null;
        return (arriba, baseFila, izq, der, abajo);
    }

    private static float[]? Dibujar(string texto, string familia, FontStyle estilo, float em, out int w, out int h, out float baseY)
    {
        w = h = 0; baseY = 0;
        if (texto.Length == 0) return null;
        using var f = new Font(familia, em, estilo, GraphicsUnit.Pixel);
        baseY = em * 0.25f + em * f.FontFamily.GetCellAscent(estilo) / f.FontFamily.GetEmHeight(estilo);
        SizeF tam;
        using (var bm = new Bitmap(1, 1)) using (var gm = Graphics.FromImage(bm))
            tam = gm.MeasureString(texto, f, PointF.Empty, StringFormat.GenericTypographic);
        w = (int)tam.Width + (int)em; h = (int)(em * 1.6f);
        if (w > 12000) return null;
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.DrawString(texto, f, Brushes.Black, em * 0.4f, em * 0.25f, StringFormat.GenericTypographic);
        }
        var p = Pixeles.De(bmp);
        var r = new float[w * h];
        for (int k = 0; k < r.Length; k++)
        {
            int i = k * 4;
            float lum = (p.Px[i + 2] * 299 + p.Px[i + 1] * 587 + p.Px[i] * 114) / 1000f;
            r[k] = Math.Clamp(((255 - lum) / 255f - 0.25f) / 0.5f, 0, 1);
        }
        return r;
    }

    /// <summary>Lleva un recorte (sx, sy, sw, sh) de un mapa de tinta a tw×th (promedio de área).</summary>
    private static float[] Remuestrear(float[] src, int srcW, int sx, int sy, int sw, int sh, int tw, int th)
    {
        var r = new float[tw * th];
        int srcH = src.Length / srcW;
        float fx = sw / (float)tw, fy = sh / (float)th;
        for (int y = 0; y < th; y++)
        {
            int y0 = sy + (int)(y * fy), y1 = Math.Max(y0 + 1, sy + (int)((y + 1) * fy));
            for (int x = 0; x < tw; x++)
            {
                int x0 = sx + (int)(x * fx), x1 = Math.Max(x0 + 1, sx + (int)((x + 1) * fx));
                float s = 0; int n = 0;
                for (int yy = y0; yy < y1; yy++)
                    for (int xx = x0; xx < x1; xx++)
                    {
                        n++;
                        if (yy >= 0 && yy < srcH && xx >= 0 && xx < srcW) s += src[yy * srcW + xx];
                    }
                r[y * tw + x] = n > 0 ? s / n : 0;
            }
        }
        return r;
    }

    private static void Suavizar(float[] a, int w, int h)
    {
        var t = (float[])a.Clone();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float s = 0; int n = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                        s += t[yy * w + xx]; n++;
                    }
                a[y * w + x] = s / n;
            }
    }

    private static float Dice(float[] a, float[] b)
    {
        double inter = 0, suma = 0;
        for (int i = 0; i < a.Length; i++) { inter += Math.Min(a[i], b[i]); suma += a[i] + b[i]; }
        return suma <= 0 ? 0 : (float)(2 * inter / suma);
    }

    private static int Mediana(List<byte> v)
    {
        var c = new int[256];
        foreach (var b in v) c[b]++;
        int mitad = v.Count / 2, acum = 0;
        for (int i = 0; i < 256; i++) { acum += c[i]; if (acum > mitad) return i; }
        return 255;
    }

    private static float Percentil(float[] v, float p)
    {
        if (v.Length == 0) return 0;
        var c = (float[])v.Clone();
        Array.Sort(c);
        return c[Math.Clamp((int)(p * (c.Length - 1)), 0, c.Length - 1)];
    }
}
