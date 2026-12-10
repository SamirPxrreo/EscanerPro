using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace EscanerPro;

/// <summary>Filtros prestablecidos para documentos (al estilo de las apps de escaneo con el teléfono).</summary>
public enum FiltroDoc { Original, Auto, SinSombras, ColorMagico, Grises, BlancoYNegro, AhorroTinta }

public static class Filtros
{
    public static readonly (FiltroDoc Filtro, string Nombre, string Ayuda)[] Todos =
    {
        (FiltroDoc.Original, "Original", "La página tal como salió del escáner."),
        (FiltroDoc.Auto, "Auto", "Corrige brillo, contraste y colores apagados."),
        (FiltroDoc.SinSombras, "Sin sombras", "Fondo blanco parejo: quita sombras y manchas de luz, conserva los colores."),
        (FiltroDoc.ColorMagico, "Color mágico", "Fondo blanco, texto más negro y colores más vivos (sellos, firmas, logos)."),
        (FiltroDoc.Grises, "Grises", "Escala de grises con fondo blanco y texto nítido."),
        (FiltroDoc.BlancoYNegro, "B/N documento", "Solo blanco y negro puro: ideal para texto, el archivo pesa muy poco."),
        (FiltroDoc.AhorroTinta, "Ahorro de tinta", "Fondo blanco y texto gris oscuro: gasta menos tinta o tóner al imprimir."),
    };

    public static string NombreDe(FiltroDoc f) => Todos.First(t => t.Filtro == f).Nombre;

    /// <summary>Devuelve una imagen nueva (32 bpp) con el filtro aplicado. No modifica la original.</summary>
    public static Bitmap Aplicar(Bitmap origen, FiltroDoc filtro)
    {
        int w = origen.Width, h = origen.Height;
        var px = Leer(origen, out _);
        if (filtro != FiltroDoc.Original)
        {
            switch (filtro)
            {
                case FiltroDoc.Auto: Niveles(px, 0.004, 0.996, 0.92); break;
                case FiltroDoc.SinSombras: Normalizar(px, w, h); PuntoNegro(px, 0.004); break;
                case FiltroDoc.ColorMagico: Normalizar(px, w, h); PuntoNegro(px, 0.01); ColorMagico(px); break;
                case FiltroDoc.Grises: Normalizar(px, w, h); PuntoNegro(px, 0.01); Grises(px, 1.25); break;
                case FiltroDoc.BlancoYNegro: Normalizar(px, w, h); PuntoNegro(px, 0.01); Umbral(px, 0); break;
                case FiltroDoc.AhorroTinta: Normalizar(px, w, h); PuntoNegro(px, 0.01); Umbral(px, 95); break;
            }
        }
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (int y = 0; y < h; y++) Marshal.Copy(px, y * w * 4, d.Scan0 + y * d.Stride, w * 4);
        bmp.UnlockBits(d);
        bmp.SetResolution(origen.HorizontalResolution, origen.VerticalResolution);
        return bmp;
    }

    /// <summary>¿El resultado es solo blanco y negro? (se guarda en PNG, que lo comprime mucho mejor).</summary>
    public static bool EsBinario(FiltroDoc f) => f is FiltroDoc.BlancoYNegro;

    private static byte[] Leer(Bitmap bmp, out int stride)
    {
        int w = bmp.Width, h = bmp.Height;
        Bitmap fuente = bmp;
        bool copia = bmp.PixelFormat != PixelFormat.Format32bppArgb;
        if (copia)
        {
            fuente = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(fuente);
            g.DrawImage(bmp, 0, 0, w, h);
        }
        var d = fuente.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++) Marshal.Copy(d.Scan0 + y * d.Stride, px, y * w * 4, w * 4);
        fuente.UnlockBits(d);
        if (copia) fuente.Dispose();
        stride = w * 4;
        return px;
    }

    /// <summary>
    /// Estima el color del papel en cada zona (iluminación) y divide por él: el fondo queda blanco parejo
    /// aunque haya sombras, y el texto conserva su contraste.
    /// </summary>
    private static void Normalizar(byte[] px, int w, int h)
    {
        int celda = Math.Max(12, Math.Min(w, h) / 40);
        int cw = (w + celda - 1) / celda, ch = (h + celda - 1) / celda;
        var fondo = new float[cw * ch * 3];
        // Por celda: el percentil 90 de cada canal (el papel suele ser lo más claro de la zona).
        Parallel.For(0, ch, cy =>
        {
            var hist = new int[3 * 256];
            for (int cx = 0; cx < cw; cx++)
            {
                Array.Clear(hist);
                int x0 = cx * celda, y0 = cy * celda, x1 = Math.Min(w, x0 + celda), y1 = Math.Min(h, y0 + celda), n = 0;
                for (int y = y0; y < y1; y += 2)
                {
                    int i = (y * w + x0) * 4;
                    for (int x = x0; x < x1; x += 2, i += 8) { hist[px[i]]++; hist[256 + px[i + 1]]++; hist[512 + px[i + 2]]++; n++; }
                }
                int objetivo = (int)(n * 0.90);
                for (int c = 0; c < 3; c++)
                {
                    int acum = 0, v = 255;
                    for (int k = 0; k < 256; k++) { acum += hist[c * 256 + k]; if (acum >= objetivo) { v = k; break; } }
                    fondo[(cy * cw + cx) * 3 + c] = v;
                }
            }
        });
        // Las celdas tapadas por texto o fotos se rellenan con las vecinas más claras (máximo 3×3) y se suaviza.
        fondo = Suavizar(Maximo(Maximo(fondo, cw, ch), cw, ch), cw, ch);   // objetos de hasta ~5 celdas (sellos, logos) no cuentan como fondo
        fondo = Suavizar(fondo, cw, ch);

        Parallel.For(0, h, y =>
        {
            float fy = Math.Clamp((y + 0.5f) / celda - 0.5f, 0, ch - 1);
            int y0 = (int)fy, y1 = Math.Min(ch - 1, y0 + 1);
            float ty = fy - y0;
            int i = y * w * 4;
            for (int x = 0; x < w; x++, i += 4)
            {
                float fx = Math.Clamp((x + 0.5f) / celda - 0.5f, 0, cw - 1);
                int x0 = (int)fx, x1 = Math.Min(cw - 1, x0 + 1);
                float tx = fx - x0;
                for (int c = 0; c < 3; c++)
                {
                    float a = fondo[(y0 * cw + x0) * 3 + c], b = fondo[(y0 * cw + x1) * 3 + c];
                    float cc = fondo[(y1 * cw + x0) * 3 + c], d = fondo[(y1 * cw + x1) * 3 + c];
                    float bg = (a + (b - a) * tx) * (1 - ty) + (cc + (d - cc) * tx) * ty;
                    bg = Math.Max(bg, 48);   // zonas muy oscuras (fotos negras) no se «aclaran» de más
                    px[i + c] = (byte)Math.Min(255f, px[i + c] * 255f / bg);
                }
            }
        });
    }

    /// <summary>
    /// Tras quitar la sombra el texto puede quedar gris claro: se lleva el percentil más oscuro a negro
    /// (misma curva para los tres canales, así no cambian los colores).
    /// </summary>
    private static void PuntoNegro(byte[] px, double _)
    {
        // La «tinta» típica: la mediana de los píxeles que no son papel. Se oscurece hasta que esa
        // mediana quede casi negra (así no manda un sello o foto grande, como pasaría con un percentil).
        var hist = new long[256];
        for (int i = 0; i < px.Length; i += 8) hist[(px[i + 2] * 77 + px[i + 1] * 150 + px[i] * 29) >> 8]++;
        long tinta = 0;
        for (int k = 0; k < 225; k++) tinta += hist[k];
        if (tinta < 50) return;   // página casi en blanco
        long mitad = tinta / 2, acum = 0; int mediana = 0;
        for (int k = 0; k < 225; k++) { acum += hist[k]; if (acum >= mitad) { mediana = k; break; } }
        double ganancia = Math.Clamp((255 - 40) / (double)Math.Max(1, 255 - mediana), 1, 5);
        var t = new byte[256];
        for (int k = 0; k < 256; k++)
        {
            double v = 255 - (255 - k) * ganancia;
            // Papel casi blanco → blanco del todo (con rampa suave, sin cortes duros en los bordes del texto).
            if (v >= 236) v = 255;
            else if (v > 205) v += (v - 205) / (236 - 205) * (255 - 236);
            t[k] = (byte)Math.Clamp(Math.Round(v), 0, 255);
        }
        Parallel.For(0, px.Length / 4, i => { int j = i * 4; px[j] = t[px[j]]; px[j + 1] = t[px[j + 1]]; px[j + 2] = t[px[j + 2]]; });
    }

    private static float[] Maximo(float[] v, int cw, int ch)
    {
        var r = new float[v.Length];
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < cw; x++)
                for (int c = 0; c < 3; c++)
                {
                    float m = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = Math.Clamp(x + dx, 0, cw - 1), yy = Math.Clamp(y + dy, 0, ch - 1);
                            m = Math.Max(m, v[(yy * cw + xx) * 3 + c]);
                        }
                    r[(y * cw + x) * 3 + c] = m;
                }
        return r;
    }

    private static float[] Suavizar(float[] v, int cw, int ch)
    {
        var r = new float[v.Length];
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < cw; x++)
                for (int c = 0; c < 3; c++)
                {
                    float s = 0; int n = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= cw || yy >= ch) continue;
                            s += v[(yy * cw + xx) * 3 + c]; n++;
                        }
                    r[(y * cw + x) * 3 + c] = s / n;
                }
        return r;
    }

    /// <summary>Estira el rango de cada canal entre los percentiles dados, con un toque de gamma.</summary>
    private static void Niveles(byte[] px, double bajo, double alto, double gamma)
    {
        var tablas = new byte[3][];
        long total = px.Length / 4;
        for (int c = 0; c < 3; c++)
        {
            var hist = new long[256];
            for (int i = c; i < px.Length; i += 16) hist[px[i]]++;   // muestreo cada 4 píxeles
            long n = hist.Sum();
            int lo = Percentil(hist, n, bajo), hi = Percentil(hist, n, alto);
            lo = Math.Min(lo, 60);   // el negro se toca poco: estirarlo por canal tiñe la página
            if (hi - lo < 40) { lo = 0; hi = 255; }
            var t = new byte[256];
            for (int k = 0; k < 256; k++)
            {
                double v = Math.Clamp((k - lo) / (double)(hi - lo), 0, 1);
                t[k] = (byte)Math.Round(255 * Math.Pow(v, gamma));
            }
            tablas[c] = t;
        }
        Parallel.For(0, (int)total, i => { int j = i * 4; px[j] = tablas[0][px[j]]; px[j + 1] = tablas[1][px[j + 1]]; px[j + 2] = tablas[2][px[j + 2]]; });
    }

    private static int Percentil(long[] hist, long n, double p)
    {
        long objetivo = (long)(n * p), acum = 0;
        for (int k = 0; k < 256; k++) { acum += hist[k]; if (acum >= objetivo) return k; }
        return 255;
    }

    private static void ColorMagico(byte[] px)
    {
        // Curva en S: oscurece el texto y blanquea el fondo; luego más saturación.
        var curva = new byte[256];
        for (int k = 0; k < 256; k++)
        {
            double v = k / 255.0;
            v = v < 0.9 ? Math.Pow(v / 0.9, 1.55) * 0.9 : 0.9 + (v - 0.9) * 1.6;
            curva[k] = (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
        }
        Parallel.For(0, px.Length / 4, i =>
        {
            int j = i * 4;
            float b = curva[px[j]], g = curva[px[j + 1]], r = curva[px[j + 2]];
            float l = 0.299f * r + 0.587f * g + 0.114f * b;
            const float sat = 1.45f;
            px[j] = (byte)Math.Clamp(l + (b - l) * sat, 0, 255);
            px[j + 1] = (byte)Math.Clamp(l + (g - l) * sat, 0, 255);
            px[j + 2] = (byte)Math.Clamp(l + (r - l) * sat, 0, 255);
        });
    }

    private static void Grises(byte[] px, double contraste)
    {
        var curva = new byte[256];
        for (int k = 0; k < 256; k++)
        {
            double v = Math.Clamp((k / 255.0 - 0.5) * contraste + 0.5, 0, 1);
            curva[k] = (byte)Math.Round(255 * Math.Pow(v, 1.15));
        }
        Parallel.For(0, px.Length / 4, i =>
        {
            int j = i * 4;
            byte l = curva[(px[j + 2] * 77 + px[j + 1] * 150 + px[j] * 29) >> 8];
            px[j] = px[j + 1] = px[j + 2] = l;
        });
    }

    /// <summary>
    /// Blanco y negro sobre la imagen ya normalizada (fondo ≈ 255). El umbral sale de Otsu, acotado para
    /// no perder trazos finos. <paramref name="tinta"/> &gt; 0: el texto queda gris en vez de negro.
    /// </summary>
    private static void Umbral(byte[] px, byte tinta)
    {
        var hist = new long[256];
        for (int i = 0; i < px.Length; i += 16) hist[(px[i + 2] * 77 + px[i + 1] * 150 + px[i] * 29) >> 8]++;
        int t = Math.Clamp(Otsu(hist), 150, 215);
        Parallel.For(0, px.Length / 4, i =>
        {
            int j = i * 4;
            int l = (px[j + 2] * 77 + px[j + 1] * 150 + px[j] * 29) >> 8;
            byte v = l < t ? tinta : (byte)255;
            px[j] = px[j + 1] = px[j + 2] = v;
        });
    }

    private static int Otsu(long[] hist)
    {
        long total = hist.Sum();
        double suma = 0;
        for (int k = 0; k < 256; k++) suma += k * (double)hist[k];
        double sumaB = 0, mejor = -1; long wB = 0; int umbral = 180;
        for (int k = 0; k < 256; k++)
        {
            wB += hist[k];
            if (wB == 0) continue;
            long wF = total - wB;
            if (wF == 0) break;
            sumaB += k * (double)hist[k];
            double mB = sumaB / wB, mF = (suma - sumaB) / wF;
            double entre = (double)wB * wF * (mB - mF) * (mB - mF);
            if (entre > mejor) { mejor = entre; umbral = k; }
        }
        return umbral;
    }
}
