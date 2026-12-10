using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace EscanerPro;

/// <summary>
/// Diseño visual de EscanerPro: colores, tipografía, medidas y tiempos de animación en un solo lugar.
/// Dirección: «tinta azul sobre papel» — superficies claras y frías, tarjetas blancas con sombra suave,
/// un azul intenso como color de acción y un encabezado con degradado profundo.
/// </summary>
public static class Tema
{
    // ── Colores ──
    public static readonly Color Acento = Color.FromArgb(37, 99, 235);          // azul 600 (texto blanco 5,2:1)
    public static readonly Color AcentoHover = Color.FromArgb(29, 78, 216);     // azul 700
    public static readonly Color AcentoPulsado = Color.FromArgb(30, 64, 175);   // azul 800
    public static readonly Color AcentoSuave = Color.FromArgb(226, 236, 255);   // fondo de herramienta activa
    public static readonly Color AcentoTexto = Color.FromArgb(29, 78, 216);     // texto azul sobre blanco (6,7:1)

    public static readonly Color EncabezadoA = Color.FromArgb(11, 31, 77);      // degradado del encabezado
    public static readonly Color EncabezadoB = Color.FromArgb(24, 64, 160);
    public static readonly Color EncabezadoC = Color.FromArgb(46, 104, 226);

    public static readonly Color Fondo = Color.FromArgb(236, 240, 246);         // fondo de la aplicación
    public static readonly Color FondoPanel = Color.FromArgb(243, 246, 250);    // panel lateral
    public static readonly Color Superficie = Color.White;                      // tarjetas y barras
    public static readonly Color SuperficieHover = Color.FromArgb(241, 245, 251);
    public static readonly Color SuperficiePulsada = Color.FromArgb(228, 234, 243);
    public static readonly Color Borde = Color.FromArgb(218, 224, 233);
    public static readonly Color BordeFuerte = Color.FromArgb(194, 203, 216);
    public static readonly Color Separador = Color.FromArgb(226, 231, 238);

    public static readonly Color Texto = Color.FromArgb(17, 24, 39);            // casi negro
    public static readonly Color TextoSecundario = Color.FromArgb(75, 85, 104); // 7,4:1 sobre blanco
    public static readonly Color TextoTenue = Color.FromArgb(100, 112, 132);    // 4,9:1 sobre blanco
    public static readonly Color TextoDeshabilitado = Color.FromArgb(160, 168, 182);

    public static readonly Color Exito = Color.FromArgb(22, 163, 74);
    public static readonly Color Peligro = Color.FromArgb(220, 38, 38);
    public static readonly Color Aviso = Color.FromArgb(217, 119, 6);

    public static readonly Color Visor = Color.FromArgb(46, 51, 59);            // alrededor de la página
    public static readonly Color Miniaturas = Color.FromArgb(232, 236, 242);

    // ── Medidas ──
    public const int Radio = 8;           // botones, campos
    public const int RadioTarjeta = 12;   // tarjetas
    public const int AltoBoton = 34;
    public const int AltoBotonHerramienta = 32;

    // ── Tiempos de animación (ms) ──
    public const int DuracionHover = 140;
    public const int DuracionPulsar = 90;
    public const int DuracionEntrada = 240;
    public const int DuracionSalida = 170;
    public const int DuracionTransicion = 230;

    // ── Tipografía ──
    private static readonly HashSet<string> Familias =
        new(FontFamily.Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);

    /// <summary>Segoe UI Variable si existe (Windows 11); si no, Segoe UI.</summary>
    public static readonly string FamiliaTexto = Familias.Contains("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    public static readonly string FamiliaTitulo = Familias.Contains("Segoe UI Variable Display") ? "Segoe UI Variable Display" : "Segoe UI";
    public static readonly string FamiliaSemibold = Familias.Contains("Segoe UI Variable Text Semibold") ? "Segoe UI Variable Text Semibold" : "Segoe UI Semibold";
    public static readonly string FamiliaTituloSemibold = Familias.Contains("Segoe UI Variable Display Semib") ? "Segoe UI Variable Display Semib"
        : Familias.Contains("Segoe UI Variable Display Semibold") ? "Segoe UI Variable Display Semibold" : "Segoe UI Semibold";
    /// <summary>Íconos del sistema (Segoe Fluent Icons en Windows 11, Segoe MDL2 Assets en Windows 10).</summary>
    public static readonly string FamiliaIconos = Familias.Contains("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    public static readonly Font Normal = new(FamiliaTexto, 9.5f);
    public static readonly Font Pequena = new(FamiliaTexto, 8.75f);
    public static readonly Font Semibold = new(FamiliaSemibold, 9.5f);
    public static readonly Font SemiboldPequena = new(FamiliaSemibold, 8.75f);
    public static readonly Font Etiqueta = new(FamiliaSemibold, 8f);
    public static readonly Font TituloTarjeta = new(FamiliaSemibold, 10f);
    public static readonly Font TituloApp = new(FamiliaTituloSemibold, 15f);
    public static readonly Font Subtitulo = new(FamiliaTexto, 9f);
    public static readonly Font Grande = new(FamiliaTexto, 11f);
    public static readonly Font Icono = new(FamiliaIconos, 11f);
    public static readonly Font IconoPequeno = new(FamiliaIconos, 9f);
    public static readonly Font IconoGrande = new(FamiliaIconos, 15f);

    /// <summary>
    /// Si Windows tiene desactivadas las animaciones (accesibilidad: «Mostrar animaciones»),
    /// todo salta directamente al estado final.
    /// </summary>
    public static bool Animaciones { get; } = LeerAnimaciones();

    private static bool LeerAnimaciones()
    {
        try { return !SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, out bool si, 0) || si; }
        catch { return true; }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint accion, uint param, out bool valor, uint ini);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    /// <summary>Aplica el estilo del Explorador de Windows (resaltado redondeado al pasar el ratón) a listas y árboles.</summary>
    public static void EstiloExplorador(Control c)
    {
        void Aplicar() { try { SetWindowTheme(c.Handle, "Explorer", null); } catch { } }
        if (c.IsHandleCreated) Aplicar();
        c.HandleCreated += (_, _) => Aplicar();
    }

    // ── Utilidades de dibujo ──

    public static Color Mezclar(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    public static Color ConAlfa(Color c, int alfa) => Color.FromArgb(Math.Clamp(alfa, 0, 255), c);

    /// <summary>Rectángulo redondeado (lo crea el llamador; recuerde liberarlo).</summary>
    public static GraphicsPath Redondeado(RectangleF r, float radio)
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

    /// <summary>Sombra suave (varias capas translúcidas) alrededor de un rectángulo redondeado.</summary>
    public static void Sombra(Graphics g, RectangleF r, float radio, int capas = 6, int alfaMax = 22, float desplY = 2f)
    {
        using var pincel = new SolidBrush(Color.Black);
        for (int i = capas; i >= 1; i--)
        {
            float k = i;
            var rr = new RectangleF(r.X - k + 1, r.Y - k + 1 + desplY, r.Width + 2 * k - 2, r.Height + 2 * k - 2);
            pincel.Color = Color.FromArgb(Math.Max(1, alfaMax * (capas - i + 1) / (capas * 3)), 15, 23, 42);
            using var p = Redondeado(rr, radio + k);
            g.FillPath(pincel, p);
        }
    }

    public static void Calidad(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }
}

/// <summary>Íconos de Segoe Fluent Icons / Segoe MDL2 Assets usados en la interfaz.</summary>
public static class Iconos
{
    public const string Escanear = "";
    public const string Detener = "";
    public const string Guardar = "";
    public const string GuardarComo = "";
    public const string Atras = "";
    public const string Abrir = "";
    public const string AbrirCarpeta = "";
    public const string NuevaCarpeta = "";
    public const string Eliminar = "";
    public const string Girar = "";
    public const string Deshacer = "";
    public const string Pagina = "";
    public const string Documento = "";
    public const string Agregar = "";
    public const string Explorador = "";
    public const string Buscar = "";
    public const string Actualizar = "";
    public const string Mas = "";
    public const string Abajo = "";
    public const string Carpeta = "";
    public const string Escaner = "";
    public const string Ajustes = "";
    public const string Imagen = "";
    public const string Texto = "";
    public const string Guardado = "";
    public const string Candado = "";
    public const string Ok = "";
    public const string Completado = "";
    public const string Info = "";
    public const string Error = "";
    public const string Seleccionar = "";
    public const string Firma = "";
    public const string Resaltar = "";
    public const string Lapiz = "";
    public const string Rectangulo = "";
    public const string Corrector = "";
    public const string Paleta = "";
    public const string Ventana = "";
    public const string OtroPrograma = "";
    public const string Mejorar = "";
}
