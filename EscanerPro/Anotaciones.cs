using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace EscanerPro;

public enum Herramienta { Seleccionar, Texto, Resaltar, Lapiz, Rectangulo, Corrector, SeleccionarTexto, EditarTexto }

/// <summary>
/// Un elemento agregado encima de una página (firma, texto, resaltado…). Mientras el documento está
/// abierto se puede mover, cambiar de tamaño o borrar; al guardar se "estampa" en la imagen de la página.
/// Las coordenadas son proporcionales a la página (0 a 1), así no dependen del zoom ni de la resolución.
/// </summary>
public abstract class Anotacion
{
    public RectangleF Caja;
    public Color Color = Color.Black;

    /// <summary>Al estirar desde una esquina, conserva la forma (imágenes y texto).</summary>
    public virtual bool MantenerProporcion => false;
    public abstract string Nombre { get; }

    /// <summary>Dibuja el elemento sobre una página que ocupa el rectángulo <paramref name="pagina"/>.</summary>
    public abstract void Dibujar(Graphics g, RectangleF pagina, bool final);

    public RectangleF EnPixeles(RectangleF pagina) => new(
        pagina.X + Caja.X * pagina.Width, pagina.Y + Caja.Y * pagina.Height, Caja.Width * pagina.Width, Caja.Height * pagina.Height);

    public Anotacion Clonar()
    {
        var c = (Anotacion)MemberwiseClone();
        c.CopiarProfundo();
        return c;
    }
    protected virtual void CopiarProfundo() { }
}

public sealed class AnotImagen : Anotacion
{
    public Bitmap Original = null!;          // tal como se importó
    public bool FondoTransparente;
    // Caché compartida entre las copias (deshacer clona los elementos): la imagen sin fondo se calcula una vez.
    private sealed class Cache { public Bitmap? SinFondo; }
    private Cache _cache = new();
    public override bool MantenerProporcion => true;
    public override string Nombre => "Imagen";

    public Bitmap Imagen => FondoTransparente ? (_cache.SinFondo ??= QuitarFondoBlanco(Original)) : Original;

    public override void Dibujar(Graphics g, RectangleF pagina, bool final)
    {
        var r = EnPixeles(pagina);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(Imagen, r);
    }

    /// <summary>Vuelve transparente el papel blanco de una firma escaneada (con borde suave).</summary>
    public static Bitmap QuitarFondoBlanco(Bitmap origen)
    {
        var b = new Bitmap(origen.Width, origen.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(b)) g.DrawImage(origen, 0, 0, origen.Width, origen.Height);
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var px = new byte[d.Stride * b.Height];
        Marshal.Copy(d.Scan0, px, 0, px.Length);
        for (int i = 0; i < px.Length; i += 4)
        {
            int lum = (px[i] * 114 + px[i + 1] * 587 + px[i + 2] * 299) / 1000;
            // 235 o más: papel → transparente; 170..235: transición suave; menos: tinta.
            int alfa = lum >= 235 ? 0 : lum <= 170 ? 255 : (235 - lum) * 255 / 65;
            px[i + 3] = (byte)Math.Min(px[i + 3], alfa);
        }
        Marshal.Copy(px, 0, d.Scan0, px.Length);
        b.UnlockBits(d);
        return b;
    }

    protected override void CopiarProfundo() { } // las imágenes no se modifican: se comparten
}

public sealed class AnotTexto : Anotacion
{
    public string Texto = "";
    public float TamFuente = 0.016f;          // proporción de la altura de la página (≈ 12 pt en carta)
    public bool Negrita;
    public override bool MantenerProporcion => true;
    public override string Nombre => "Texto";

    public Font Fuente(RectangleF pagina) =>
        new("Arial", Math.Max(1f, TamFuente * pagina.Height), Negrita ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);

    /// <summary>Ajusta el tamaño de la caja al texto (al crearlo o editarlo).</summary>
    public void AjustarCaja(RectangleF paginaRef)
    {
        using var f = Fuente(paginaRef);
        using var bmp = new Bitmap(1, 1);
        using var g = Graphics.FromImage(bmp);
        var t = g.MeasureString(Texto.Length == 0 ? " " : Texto, f, PointF.Empty, StringFormat.GenericTypographic);
        Caja.Width = (t.Width + f.Size * 0.3f) / paginaRef.Width;
        Caja.Height = (t.Height + f.Size * 0.1f) / paginaRef.Height;
    }

    public override void Dibujar(Graphics g, RectangleF pagina, bool final)
    {
        var r = EnPixeles(pagina);
        // Si la caja se estiró, la letra crece en proporción.
        using var f = Fuente(pagina);
        using var b = new SolidBrush(Color);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var estado = g.Save();
        using var bmp = new Bitmap(1, 1);
        using var gm = Graphics.FromImage(bmp);
        var natural = gm.MeasureString(Texto.Length == 0 ? " " : Texto, f, PointF.Empty, StringFormat.GenericTypographic);
        float esc = Math.Max(0.05f, Math.Min(r.Width / Math.Max(1, natural.Width + f.Size * 0.3f), r.Height / Math.Max(1, natural.Height + f.Size * 0.1f)));
        g.TranslateTransform(r.X + f.Size * 0.15f * esc, r.Y);
        g.ScaleTransform(esc, esc);
        g.DrawString(Texto, f, b, PointF.Empty, StringFormat.GenericTypographic);
        g.Restore(estado);
    }
}

/// <summary>
/// Reemplazo de una línea de texto reconocida («Editar texto»): tapa la línea original con el color
/// del fondo y escribe encima el texto nuevo con la letra, el tamaño y el color estimados, sobre la
/// misma línea base. Con texto vacío solo borra la línea.
/// </summary>
public sealed class AnotTextoEditado : Anotacion
{
    public string Texto = "";
    public string TextoOriginal = "";
    /// <summary>Caja de la línea reconocida (sin margen), en proporción de la página.</summary>
    public RectangleF CajaOriginal;
    /// <summary>Zona que se tapa con <see cref="ColorFondo"/> (en proporción de la página).</summary>
    public RectangleF Borrado;
    public Color ColorFondo = Color.White;
    public string Fuente = "Arial";
    public bool Negrita;
    /// <summary>Tamaño de letra (em) como proporción del alto de la página.</summary>
    public float TamFuente = 0.016f;
    /// <summary>Inicio del texto y línea base, en proporción de la página.</summary>
    public float X, LineaBase;
    /// <summary>Alto/ancho de la página (para medir el texto en proporción).</summary>
    public float Aspecto = 1.294f;
    // La Caja con la que se calcularon Borrado, X y LineaBase: si después se mueve o estira la Caja,
    // todo se traslada/escala con ella.
    private RectangleF _ref;

    public override bool MantenerProporcion => true;
    public override string Nombre => "Texto editado";

    /// <summary>Crea el reemplazo de una línea reconocida.</summary>
    public static AnotTextoEditado DesdeLinea(LineaOcr l, TextoPagina pagina, string texto)
    {
        float W = Math.Max(1, pagina.AnchoPx), H = Math.Max(1, pagina.AltoPx);
        var c = l.Caja;
        float altoPx = c.Height * H;
        // Margen para tapar también el borde suavizado de las letras, sin invadir las líneas vecinas.
        float arriba = Math.Max(2, altoPx * 0.1f) / H, abajo = arriba;
        float lado = Math.Max(3, altoPx * 0.25f) / W, izq = lado, der = lado;
        foreach (var o in pagina.Lineas)
        {
            if (ReferenceEquals(o, l)) continue;
            var k = o.Caja;
            bool solapaX = k.Left < c.Right && k.Right > c.Left;
            bool solapaY = k.Top < c.Bottom && k.Bottom > c.Top;
            if (solapaX && k.Bottom <= c.Top + c.Height * 0.3f) arriba = Math.Min(arriba, Math.Max(0, (c.Top - k.Bottom) / 2));
            if (solapaX && k.Top >= c.Bottom - c.Height * 0.3f) abajo = Math.Min(abajo, Math.Max(0, (k.Top - c.Bottom) / 2));
            if (solapaY && k.Right <= c.Left) izq = Math.Min(izq, Math.Max(0, (c.Left - k.Right) / 2));
            if (solapaY && k.Left >= c.Right) der = Math.Min(der, Math.Max(0, (k.Left - c.Right) / 2));
        }
        var a = new AnotTextoEditado
        {
            Texto = texto,
            TextoOriginal = l.Texto,
            CajaOriginal = c,
            Borrado = RectangleF.FromLTRB(c.Left - izq, c.Top - arriba, c.Right + der, c.Bottom + abajo),
            ColorFondo = l.ColorFondo,
            Color = l.ColorTexto,
            Fuente = l.Fuente,
            Negrita = l.Negrita,
            TamFuente = l.TamFuente,
            X = l.InicioX,
            LineaBase = l.LineaBase,
            Aspecto = H / W,
        };
        a.Ajustar();
        return a;
    }

    public Font CrearFuente(float emPx) =>
        new(Fuente, Math.Max(1f, emPx), Negrita ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);

    /// <summary>Ascenso y descenso de la letra (proporción del em).</summary>
    private (float asc, float desc) Metricas(Font f)
    {
        var fam = f.FontFamily; var st = f.Style;
        float em = fam.GetEmHeight(st);
        return (fam.GetCellAscent(st) / em, fam.GetCellDescent(st) / em);
    }

    /// <summary>Recalcula la Caja (unión de la zona tapada y el texto) después de cambiar el texto o el estilo.</summary>
    public void Ajustar()
    {
        // Si ya se había movido/estirado, primero se "hornea" esa transformación en la geometría.
        if (_ref.Width > 0 && _ref.Height > 0 && _ref != Caja)
        {
            float sx = Caja.Width / _ref.Width, sy = Caja.Height / _ref.Height;
            PointF M(float x, float y) => new(Caja.X + (x - _ref.X) * sx, Caja.Y + (y - _ref.Y) * sy);
            var p0 = M(Borrado.Left, Borrado.Top); var p1 = M(Borrado.Right, Borrado.Bottom);
            Borrado = RectangleF.FromLTRB(p0.X, p0.Y, p1.X, p1.Y);
            var pc0 = M(CajaOriginal.Left, CajaOriginal.Top); var pc1 = M(CajaOriginal.Right, CajaOriginal.Bottom);
            CajaOriginal = RectangleF.FromLTRB(pc0.X, pc0.Y, pc1.X, pc1.Y);
            var b = M(X, LineaBase); X = b.X; LineaBase = b.Y;
            TamFuente *= sy;
        }
        var caja = Borrado;
        if (Texto.Length > 0)
        {
            float W = 1000f, H = 1000f * Aspecto, em = TamFuente * H;
            using var f = CrearFuente(em);
            using var bmp = new Bitmap(1, 1);
            using var g = Graphics.FromImage(bmp);
            var t = g.MeasureString(Texto, f, PointF.Empty, StringFormat.GenericTypographic);
            var (asc, desc) = Metricas(f);
            caja = RectangleF.Union(caja, new RectangleF(X, LineaBase - asc * em / H, t.Width / W, (asc + desc) * em / H));
        }
        Caja = caja;
        _ref = caja;
    }

    private PointF Mapear(RectangleF pagina, float x, float y, out float sx, out float sy)
    {
        sx = _ref.Width > 0 ? Caja.Width / _ref.Width : 1f;
        sy = _ref.Height > 0 ? Caja.Height / _ref.Height : 1f;
        return new PointF(pagina.X + (Caja.X + (x - _ref.X) * sx) * pagina.Width, pagina.Y + (Caja.Y + (y - _ref.Y) * sy) * pagina.Height);
    }

    /// <summary>Zona tapada, en píxeles de la página dibujada.</summary>
    public RectangleF BorradoEnPixeles(RectangleF pagina)
    {
        var p0 = Mapear(pagina, Borrado.Left, Borrado.Top, out _, out _);
        var p1 = Mapear(pagina, Borrado.Right, Borrado.Bottom, out _, out _);
        return RectangleF.FromLTRB(p0.X, p0.Y, p1.X, p1.Y);
    }

    /// <summary>Inicio de la línea base del texto en píxeles de la página dibujada, y el tamaño de letra en píxeles.</summary>
    public PointF OrigenEnPixeles(RectangleF pagina, out float emPx)
    {
        var p = Mapear(pagina, X, LineaBase, out _, out float sy);
        emPx = TamFuente * pagina.Height * sy;
        return p;
    }

    /// <summary>Solo tapa la línea original (lo usa el visor mientras se edita el texto).</summary>
    public void DibujarBorrado(Graphics g, RectangleF pagina)
    {
        var estado = g.Save();
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using var b = new SolidBrush(ColorFondo);
        g.FillRectangle(b, BorradoEnPixeles(pagina));
        g.Restore(estado);
    }

    public override void Dibujar(Graphics g, RectangleF pagina, bool final)
    {
        DibujarBorrado(g, pagina);
        if (Texto.Length == 0) return;
        var b = Mapear(pagina, X, LineaBase, out float sx, out float sy);
        float em = TamFuente * pagina.Height * sy;
        if (em < 0.5f) return;
        using var f = CrearFuente(em);
        var (asc, _) = Metricas(f);
        using var pincel = new SolidBrush(Color);
        var estado = g.Save();
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.TranslateTransform(b.X, b.Y - asc * em);
        if (sy > 0 && MathF.Abs(sx / sy - 1) > 0.01f) g.ScaleTransform(sx / sy, 1);
        g.DrawString(Texto, f, pincel, PointF.Empty, StringFormat.GenericTypographic);
        g.Restore(estado);
    }
}

public sealed class AnotResaltado : Anotacion
{
    public AnotResaltado() { Color = Color.FromArgb(255, 235, 59); }
    public override string Nombre => "Resaltado";
    public override void Dibujar(Graphics g, RectangleF pagina, bool final)
    {
        // En pantalla: amarillo translúcido. Al guardar se aplica "multiplicar" (como un marcador real:
        // el texto negro sigue negro). Eso lo hace Estampar con los píxeles.
        if (final) return;
        using var b = new SolidBrush(Color.FromArgb(110, Color));
        g.FillRectangle(b, EnPixeles(pagina));
    }
}

public sealed class AnotRectangulo : Anotacion
{
    public float Grosor = 0.003f;             // proporción del ancho de la página
    public AnotRectangulo() { Color = Color.FromArgb(220, 38, 38); }
    public override string Nombre => "Rectángulo";
    public override void Dibujar(Graphics g, RectangleF pagina, bool final)
    {
        var r = EnPixeles(pagina);
        using var p = new Pen(Color, Math.Max(1f, Grosor * pagina.Width));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
    }
}

public sealed class AnotCorrector : Anotacion
{
    public AnotCorrector() { Color = Color.White; }
    public override string Nombre => "Corrector";
    public override void Dibujar(Graphics g, RectangleF pagina, bool final)
    {
        using var b = new SolidBrush(Color);
        g.FillRectangle(b, EnPixeles(pagina));
        if (!final)
            using (var p = new Pen(Color.FromArgb(90, 120, 120, 120)) { DashStyle = DashStyle.Dot })
            { var r = EnPixeles(pagina); g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height); }
    }
}

public sealed class AnotTrazo : Anotacion
{
    public List<PointF> Puntos = new();       // relativos a la Caja (0 a 1), así se estiran con ella
    public float Grosor = 0.003f;
    public override string Nombre => "Trazo";
    public override void Dibujar(Graphics g, RectangleF pagina, bool final)
    {
        if (Puntos.Count < 2) return;
        var r = EnPixeles(pagina);
        var pts = Puntos.Select(p => new PointF(r.X + p.X * r.Width, r.Y + p.Y * r.Height)).ToArray();
        using var lapiz = new Pen(Color, Math.Max(1f, Grosor * pagina.Width)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.DrawLines(lapiz, pts);
    }
    /// <summary>Convierte puntos absolutos de la página (0 a 1) en una caja y puntos relativos.</summary>
    public void Fijar(List<PointF> absolutos)
    {
        float x0 = absolutos.Min(p => p.X), y0 = absolutos.Min(p => p.Y);
        float x1 = absolutos.Max(p => p.X), y1 = absolutos.Max(p => p.Y);
        float w = Math.Max(x1 - x0, 0.002f), h = Math.Max(y1 - y0, 0.002f);
        Caja = new RectangleF(x0, y0, w, h);
        Puntos = absolutos.Select(p => new PointF((p.X - x0) / w, (p.Y - y0) / h)).ToList();
    }
    protected override void CopiarProfundo() => Puntos = new List<PointF>(Puntos);
}

/// <summary>Los elementos de una página, con su propio historial para «Deshacer».</summary>
public sealed class CapaAnotaciones
{
    public List<Anotacion> Items = new();
    private readonly Stack<List<Anotacion>> _historial = new();

    /// <summary>Texto reconocido de la página (OCR con posiciones); null si todavía no se reconoció.</summary>
    public TextoPagina? Texto { get; set; }

    public List<Anotacion> Copia() => Items.Select(a => a.Clonar()).ToList();
    public void Recordar() => Guardar(Copia());
    /// <summary>Guarda un estado tomado antes (se usa al soltar el ratón, solo si algo cambió).</summary>
    public void Guardar(List<Anotacion> estado)
    {
        _historial.Push(estado);
        if (_historial.Count > 50) { var l = _historial.ToList(); l.RemoveAt(l.Count - 1); _historial.Clear(); for (int i = l.Count - 1; i >= 0; i--) _historial.Push(l[i]); }
    }
    public bool PuedeDeshacer => _historial.Count > 0;
    public void Deshacer() { if (_historial.Count > 0) Items = _historial.Pop(); }

    /// <summary>Dibuja todos los elementos sobre la imagen completa de la página (para guardar).</summary>
    public void Estampar(Bitmap pagina)
    {
        var r = new RectangleF(0, 0, pagina.Width, pagina.Height);
        foreach (var a in Items)
        {
            if (a is AnotResaltado res) { Multiplicar(pagina, Rectangle.Round(res.EnPixeles(r)), res.Color); continue; }
            using var g = Graphics.FromImage(pagina);
            a.Dibujar(g, r, final: true);
        }
    }

    private static void Multiplicar(Bitmap b, Rectangle zona, Color c)
    {
        zona.Intersect(new Rectangle(0, 0, b.Width, b.Height));
        if (zona.Width <= 0 || zona.Height <= 0) return;
        var d = b.LockBits(zona, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var px = new byte[d.Stride * zona.Height];
        Marshal.Copy(d.Scan0, px, 0, px.Length);
        for (int y = 0; y < zona.Height; y++)
            for (int x = 0; x < zona.Width; x++)
            {
                int i = y * d.Stride + x * 4;
                px[i] = (byte)(px[i] * c.B / 255);
                px[i + 1] = (byte)(px[i + 1] * c.G / 255);
                px[i + 2] = (byte)(px[i + 2] * c.R / 255);
            }
        Marshal.Copy(px, 0, d.Scan0, px.Length);
        b.UnlockBits(d);
    }
}
