using System.Drawing.Drawing2D;

namespace EscanerPro;

/// <summary>
/// Logo de EscanerPro, dibujado por código (nítido a cualquier tamaño): un cuadro azul con una hoja
/// blanca de esquina doblada, renglones de texto y el haz de luz del escáner cruzándola.
/// Se usa para el ícono de la aplicación (EscanerPro.ico, generado con Logo.GuardarIco) y la cabecera.
/// </summary>
public static class Logo
{
    public static Bitmap Dibujar(int tam)
    {
        var bmp = new Bitmap(tam, tam, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
        float s = tam / 256f;
        bool pequeno = tam <= 24;

        // 1. Fondo: cuadro redondeado con degradado azul.
        var fondo = new RectangleF(8 * s, 8 * s, 240 * s, 240 * s);
        using (var ruta = Redondeado(fondo, 54 * s))
        {
            using var deg = new LinearGradientBrush(fondo, Color.FromArgb(47, 128, 237), Color.FromArgb(18, 62, 140), 55f);
            g.FillPath(deg, ruta);
            // Brillo sutil arriba.
            using var brillo = new LinearGradientBrush(fondo, Color.FromArgb(55, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f);
            brillo.Blend = new Blend { Factors = new[] { 0f, 1f, 1f }, Positions = new[] { 0f, 0.55f, 1f } }; // se desvanece sin corte
            g.FillPath(brillo, ruta);
        }

        // 2. Hoja con esquina doblada.
        float hx = 66 * s, hy = 40 * s, hw = 124 * s, hh = 162 * s, dob = 34 * s;
        using (var hoja = new GraphicsPath())
        {
            hoja.AddLine(hx, hy, hx + hw - dob, hy);
            hoja.AddLine(hx + hw - dob, hy, hx + hw, hy + dob);
            hoja.AddLine(hx + hw, hy + dob, hx + hw, hy + hh);
            hoja.AddLine(hx + hw, hy + hh, hx, hy + hh);
            hoja.CloseFigure();
            using (var sombra = new SolidBrush(Color.FromArgb(60, 0, 20, 60)))
            {
                g.TranslateTransform(5 * s, 7 * s);
                g.FillPath(sombra, hoja);
                g.ResetTransform();
            }
            g.FillPath(Brushes.White, hoja);
        }
        using (var pliegue = new GraphicsPath())
        {
            pliegue.AddPolygon(new[] { new PointF(hx + hw - dob, hy), new PointF(hx + hw, hy + dob), new PointF(hx + hw - dob, hy + dob) });
            using var b = new SolidBrush(Color.FromArgb(196, 214, 238));
            g.FillPath(b, pliegue);
        }

        // 3. Renglones de texto (se omiten en los tamaños mínimos, donde serían ruido).
        if (!pequeno)
        {
            using var renglon = new SolidBrush(Color.FromArgb(160, 180, 205));
            float[] largos = { 0.62f, 0.80f, 0.74f, 0.80f, 0.52f };
            for (int i = 0; i < largos.Length; i++)
            {
                float ry = hy + 52 * s + i * 21 * s;
                if (i == 2) continue; // hueco donde pasa el haz
                using var r = Redondeado(new RectangleF(hx + 18 * s, ry, (hw - 36 * s) * largos[i], 9 * s), 4.5f * s);
                g.FillPath(renglon, r);
            }
        }

        // 4. Haz del escáner: barra verde-agua luminosa que cruza la hoja, con resplandor.
        float by = hy + 96 * s;
        var haz = new RectangleF(40 * s, by - 9 * s, 176 * s, 18 * s);
        for (int i = 3; i >= 1; i--)
        {
            using var halo = new SolidBrush(Color.FromArgb(pequeno ? 0 : 38, 70, 255, 200));
            using var rh = Redondeado(RectangleF.Inflate(haz, 0, i * 5 * s), (9 + i * 5) * s);
            g.FillPath(halo, rh);
        }
        using (var rb = Redondeado(haz, 9 * s))
        using (var db = new LinearGradientBrush(haz, Color.FromArgb(0, 214, 170), Color.FromArgb(120, 255, 214), 0f))
        {
            var mezcla = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(0, 196, 160), Color.FromArgb(150, 255, 225), Color.FromArgb(0, 196, 160) },
                Positions = new[] { 0f, 0.5f, 1f },
            };
            db.InterpolationColors = mezcla;
            g.FillPath(db, rb);
        }
        using (var nucleo = new SolidBrush(Color.FromArgb(230, 255, 255, 255)))
            g.FillRectangle(nucleo, haz.X + 14 * s, by - 1.5f * s, haz.Width - 28 * s, 3 * s);

        return bmp;
    }

    private static GraphicsPath Redondeado(RectangleF r, float radio)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radio * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Escribe un .ico con varias resoluciones (PNG dentro, como los íconos modernos de Windows).</summary>
    public static void GuardarIco(string ruta, params int[] tamanos)
    {
        var imagenes = tamanos.Select(t =>
        {
            using var b = Dibujar(t);
            using var ms = new MemoryStream();
            b.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            return (t, datos: ms.ToArray());
        }).ToList();
        using var f = File.Create(ruta);
        using var w = new BinaryWriter(f);
        w.Write((short)0); w.Write((short)1); w.Write((short)imagenes.Count);
        int desplazamiento = 6 + 16 * imagenes.Count;
        foreach (var (t, datos) in imagenes)
        {
            w.Write((byte)(t >= 256 ? 0 : t)); w.Write((byte)(t >= 256 ? 0 : t));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32);
            w.Write(datos.Length); w.Write(desplazamiento);
            desplazamiento += datos.Length;
        }
        foreach (var (_, datos) in imagenes) w.Write(datos);
    }
}
