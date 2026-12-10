#pragma warning disable WFO1000 // propiedades de controles hechos por código (sin diseñador)
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace EscanerPro;

// ═════════════════════════════════════════ Animación ═════════════════════════════════════════

/// <summary>Curvas de aceleración (t de 0 a 1).</summary>
public static class Curvas
{
    public static float SalidaCubica(float t) { float u = 1 - t; return 1 - u * u * u; }
    public static float EntradaCubica(float t) => t * t * t;
    public static float EntradaSalida(float t) => t < 0.5f ? 4 * t * t * t : 1 - MathF.Pow(-2 * t + 2, 3) / 2;
    /// <summary>Sale con un pequeño rebote (para elementos que aparecen).</summary>
    public static float SalidaAtras(float t) { const float c1 = 1.4f, c3 = c1 + 1; float u = t - 1; return 1 + c3 * u * u * u + c1 * u * u; }
}

/// <summary>
/// Un único reloj para todas las animaciones (System.Windows.Forms.Timer, en el hilo de la interfaz).
/// Solo corre mientras hay algo animándose; cuando todo termina se detiene solo.
/// </summary>
public static class Animador
{
    private static readonly System.Windows.Forms.Timer Reloj = new() { Interval = 15 };
    private static readonly List<Func<bool>> Activas = new();
    private static readonly List<Func<bool>> Copia = new();
    private static readonly Stopwatch Cronometro = Stopwatch.StartNew();

    /// <summary>Solo para pruebas: congela el tiempo en este valor (ms) para dibujar un cuadro concreto.</summary>
    public static long? TiempoFijo { get; set; }
    public static long Ahora => TiempoFijo ?? Cronometro.ElapsedMilliseconds;

    static Animador() => Reloj.Tick += (_, _) => Paso();

    /// <summary>Registra un paso; se llama en cada cuadro hasta que devuelva false.</summary>
    public static void Agregar(Func<bool> paso)
    {
        if (!Activas.Contains(paso)) Activas.Add(paso);
        if (!Reloj.Enabled) Reloj.Start();
    }

    public static void Quitar(Func<bool> paso)
    {
        Activas.Remove(paso);
        if (Activas.Count == 0) Reloj.Stop();
    }

    private static void Paso()
    {
        Copia.Clear();
        Copia.AddRange(Activas);
        foreach (var p in Copia)
        {
            bool sigue;
            try { sigue = p(); } catch { sigue = false; }
            if (!sigue) Activas.Remove(p);
        }
        if (Activas.Count == 0) Reloj.Stop();
    }
}

/// <summary>Un valor que se desliza suavemente hacia un destino (se puede interrumpir y cambiar de rumbo).</summary>
public sealed class Animacion
{
    private readonly Action _cambio;
    private readonly Func<bool> _paso;
    private float _desde, _hasta;
    private long _inicio;
    private int _ms = 1;
    private Func<float, float> _curva = Curvas.SalidaCubica;

    public float Valor { get; private set; }
    public float Destino => _hasta;
    public bool Activa { get; private set; }
    /// <summary>Se dispara al llegar al destino.</summary>
    public event Action? Terminada;

    public Animacion(Action cambio, float inicial = 0)
    {
        _cambio = cambio;
        Valor = _hasta = inicial;
        _paso = Paso;
    }

    public void Ir(float destino, int ms, Func<float, float>? curva = null)
    {
        if (Math.Abs(destino - _hasta) < 1e-4f && (Activa || Math.Abs(Valor - destino) < 1e-4f)) return;
        _hasta = destino;
        if (!Tema.Animaciones || ms <= 0) { Fijar(destino); return; }
        _desde = Valor;
        _inicio = Animador.Ahora;
        _ms = ms;
        _curva = curva ?? Curvas.SalidaCubica;
        if (!Activa) { Activa = true; Animador.Agregar(_paso); }
    }

    /// <summary>Salta al valor sin animar.</summary>
    public void Fijar(float valor)
    {
        bool estaba = Activa;
        Valor = _hasta = valor;
        if (Activa) { Activa = false; Animador.Quitar(_paso); }
        _cambio();
        if (estaba) Terminada?.Invoke();
    }

    private bool Paso()
    {
        float t = Math.Clamp((Animador.Ahora - _inicio) / (float)_ms, 0f, 1f);
        Valor = _desde + (_hasta - _desde) * _curva(t);
        _cambio();
        if (t < 1f) return true;
        Activa = false;
        Terminada?.Invoke();
        return false;
    }
}

/// <summary>Animación continua (pulsos, barras indeterminadas…) mientras esté activa.</summary>
public sealed class Bucle
{
    private readonly Action _cambio;
    private readonly Func<bool> _paso;
    private long _inicio;
    public bool Activo { get; private set; }

    public Bucle(Action cambio) { _cambio = cambio; _paso = () => { if (Activo) _cambio(); return Activo; }; }

    /// <summary>Milisegundos desde que empezó.</summary>
    public long Transcurrido => Activo ? Animador.Ahora - _inicio : 0;
    /// <summary>Posición (0..1) dentro de un ciclo de <paramref name="periodoMs"/>.</summary>
    public float Fase(int periodoMs) => Activo ? (Transcurrido % periodoMs) / (float)periodoMs : 0f;

    public void Iniciar()
    {
        if (Activo) return;
        Activo = true;
        _inicio = Animador.Ahora;
        Animador.Agregar(_paso);
        _cambio();
    }

    public void Reiniciar() { _inicio = Animador.Ahora; }

    public void Detener()
    {
        if (!Activo) return;
        Activo = false;
        Animador.Quitar(_paso);
        _cambio();
    }
}

/// <summary>Pinceles reutilizables (solo hilo de la interfaz) para no crear objetos en cada cuadro.</summary>
internal static class Pinceles
{
    public static readonly SolidBrush Solido = new(Color.Black);
    public static readonly Pen Lapiz = new(Color.Black, 1f);

    public static SolidBrush De(Color c) { Solido.Color = c; return Solido; }
    public static Pen Linea(Color c, float ancho = 1f) { Lapiz.Color = c; Lapiz.Width = ancho; Lapiz.DashStyle = DashStyle.Solid; return Lapiz; }

    public static Color FondoDe(Control? c)
    {
        while (c != null && c.BackColor.A < 255) c = c.Parent;
        return c?.BackColor ?? Tema.Fondo;
    }
}

// ═════════════════════════════════════════ Botón ═════════════════════════════════════════

public enum EstiloBoton { Normal, Primario, Fantasma, Herramienta }

/// <summary>
/// Botón redondeado dibujado a mano: ícono + texto, transición de color al pasar el ratón y al pulsar,
/// anillo de foco para el teclado y un pulso «de escaneo» mientras <see cref="Pulsando"/> está activo.
/// Sigue siendo un <see cref="Button"/> (Click, Enter/Espacio, ToolTip, Enabled funcionan igual).
/// </summary>
public class BotonModerno : Button
{
    private readonly Animacion _hover, _press, _activo;
    private readonly Bucle _pulso;
    private EstiloBoton _estilo;
    private string? _icono;
    private bool _espejo, _menu, _activoB;
    private Color? _colorIcono, _muestra;
    private GraphicsPath? _ruta;
    private Size _rutaTam;
    private static LinearGradientBrush? _haz;

    public BotonModerno()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        _hover = new Animacion(Invalidate);
        _press = new Animacion(Invalidate);
        _activo = new Animacion(Invalidate);
        _pulso = new Bucle(Invalidate);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        Font = Tema.Normal;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Size = new Size(90, Tema.AltoBoton);
        MinimumSize = new Size(0, Tema.AltoBoton);
    }

    public EstiloBoton Estilo { get => _estilo; set { _estilo = value; Invalidate(); } }
    /// <summary>Glifo de <see cref="Iconos"/> (Segoe Fluent Icons).</summary>
    public string? Icono { get => _icono; set { if (_icono == value) return; _icono = value; Remedir(); } }
    /// <summary>Dibuja el ícono reflejado (p. ej. girar a la izquierda).</summary>
    public bool IconoEspejo { get => _espejo; set { _espejo = value; Invalidate(); } }
    /// <summary>Muestra una flechita: el botón abre un menú.</summary>
    public bool Menu { get => _menu; set { _menu = value; Remedir(); } }
    public Color? ColorIcono { get => _colorIcono; set { _colorIcono = value; Invalidate(); } }
    /// <summary>Muestra un círculo de color en lugar del ícono (botón «Color»).</summary>
    public Color? ColorMuestra { get => _muestra; set { if (_muestra == value) return; _muestra = value; Remedir(); } }

    /// <summary>Herramienta elegida (estilo Herramienta): fondo azul suave y borde azul.</summary>
    public bool Activo
    {
        get => _activoB;
        set { if (_activoB == value) return; _activoB = value; _activo.Ir(value ? 1 : 0, Tema.DuracionHover + 40); }
    }

    /// <summary>Pulso animado (por ejemplo, mientras se escanea).</summary>
    public bool Pulsando
    {
        get => _pulso.Activo;
        set { if (value) _pulso.Iniciar(); else _pulso.Detener(); }
    }

    private void Remedir()
    {
        Invalidate();
        if (AutoSize) { Parent?.PerformLayout(this, "Bounds"); if (Parent == null) Size = GetPreferredSize(Size.Empty); }
    }

    private int MargenH => _estilo == EstiloBoton.Herramienta ? 10 : 14;
    private bool TieneIcono => _icono != null || _muestra != null;

    public override Size GetPreferredSize(Size proposedSize)
    {
        int w = MargenH * 2;
        bool texto = !string.IsNullOrEmpty(Text);
        if (TieneIcono) w += 16 + (texto ? 8 : 0);
        if (texto) w += TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        if (_menu) w += 14;
        if (!texto && TieneIcono && !_menu) w = Math.Max(MinimumSize.Height, Height);
        return new Size(Math.Max(w, MinimumSize.Width), Math.Max(MinimumSize.Height, Tema.AltoBotonHerramienta));
    }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (Enabled) _hover.Ir(1, Tema.DuracionHover); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover.Ir(0, Tema.DuracionHover + 60); _press.Ir(0, Tema.DuracionPulsar); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) _press.Ir(1, Tema.DuracionPulsar); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _press.Ir(0, Tema.DuracionHover + 40); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space) _press.Ir(1, Tema.DuracionPulsar); }
    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); _press.Ir(0, Tema.DuracionHover); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if (!Enabled) { _hover.Fijar(0); _press.Fijar(0); }
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs pevent) { /* todo se dibuja en OnPaint */ }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Tema.Calidad(g);
        var padre = Pinceles.FondoDe(Parent);
        g.Clear(padre);
        if (_ruta == null || _rutaTam != Size)
        {
            _ruta?.Dispose();
            _ruta = Tema.Redondeado(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Tema.Radio);
            _rutaTam = Size;
        }

        float h = _hover.Valor, p = _press.Valor, a = _activo.Valor;
        bool en = Enabled;
        Color fondo, borde, texto, icono;
        switch (_estilo)
        {
            case EstiloBoton.Primario:
                fondo = Tema.Mezclar(Tema.Mezclar(Tema.Acento, Tema.AcentoHover, h), Tema.AcentoPulsado, p);
                borde = fondo;
                texto = icono = Color.White;
                if (!en) { fondo = borde = Tema.Mezclar(Tema.Acento, Color.White, 0.55f); texto = icono = Color.FromArgb(246, 249, 255); }
                break;
            case EstiloBoton.Fantasma:
            case EstiloBoton.Herramienta:
                var baseH = _estilo == EstiloBoton.Herramienta ? Tema.Superficie : padre;
                fondo = Tema.Mezclar(Tema.Mezclar(baseH, Tema.SuperficieHover, h), Tema.SuperficiePulsada, p);
                borde = _estilo == EstiloBoton.Herramienta ? Tema.Mezclar(Tema.Borde, Tema.BordeFuerte, h) : Tema.Mezclar(fondo, Tema.Borde, h);
                texto = Tema.Texto;
                icono = _colorIcono ?? Tema.TextoSecundario;
                if (a > 0)
                {
                    fondo = Tema.Mezclar(fondo, Tema.Mezclar(Tema.AcentoSuave, Color.FromArgb(208, 224, 255), p), a);
                    borde = Tema.Mezclar(borde, Tema.Acento, a);
                    texto = Tema.Mezclar(texto, Tema.AcentoTexto, a);
                    icono = Tema.Mezclar(icono, Tema.Acento, a);
                }
                break;
            default:
                fondo = Tema.Mezclar(Tema.Mezclar(Tema.Superficie, Tema.SuperficieHover, h), Tema.SuperficiePulsada, p);
                borde = Tema.Mezclar(Tema.Borde, Tema.BordeFuerte, h);
                texto = Tema.Texto;
                icono = _colorIcono ?? Tema.AcentoTexto;
                break;
        }
        if (!en && _estilo != EstiloBoton.Primario)
        {
            texto = icono = Tema.TextoDeshabilitado;
            borde = Tema.Mezclar(borde, padre, 0.35f);
        }

        // Pulso de escaneo: el fondo respira y un haz de luz recorre el botón.
        if (_pulso.Activo && en)
        {
            float f = _pulso.Fase(1500);
            float respiro = (1 - MathF.Cos(f * MathF.PI * 2)) / 2;
            fondo = Tema.Mezclar(fondo, _estilo == EstiloBoton.Primario ? Color.FromArgb(14, 165, 233) : Tema.AcentoSuave, respiro * 0.45f);
            borde = _estilo == EstiloBoton.Primario ? fondo : Tema.Mezclar(borde, Tema.Acento, respiro);
        }

        g.FillPath(Pinceles.De(fondo), _ruta);
        if (borde != fondo) g.DrawPath(Pinceles.Linea(borde), _ruta);
        if (_estilo == EstiloBoton.Primario && en)
        {
            // Brillo sutil arriba para dar volumen.
            g.DrawLine(Pinceles.Linea(Color.FromArgb(45, 255, 255, 255)), Tema.Radio, 1.5f, Width - Tema.Radio, 1.5f);
        }

        if (_pulso.Activo && en)
        {
            const int anchoHaz = 46;
            _haz ??= CrearHaz(anchoHaz);
            float x = -anchoHaz + (Width + anchoHaz * 2) * Curvas.EntradaSalida(_pulso.Fase(1500));
            var clip = g.Clip;
            g.SetClip(_ruta);
            _haz.ResetTransform();
            _haz.TranslateTransform(x, 0);
            g.FillRectangle(_haz, x, 0, anchoHaz, Height);
            g.Clip = clip;
            clip.Dispose();
        }

        // Contenido: [ícono] [texto] [flecha]
        bool hayTexto = !string.IsNullOrEmpty(Text);
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        int anchoTexto = hayTexto ? TextRenderer.MeasureText(g, Text, Font, Size.Empty, flags).Width : 0;
        int total = (TieneIcono ? 16 + (hayTexto ? 8 : 0) : 0) + anchoTexto + (_menu ? 14 : 0);
        int x0 = Math.Max(MargenH - 4, (Width - total) / 2);
        int alto = Height;
        if (_muestra is Color m)
        {
            var rc = new RectangleF(x0 + 1.5f, alto / 2f - 6.5f, 13, 13);
            g.FillEllipse(Pinceles.De(en ? m : Tema.Mezclar(m, Color.White, 0.6f)), rc);
            g.DrawEllipse(Pinceles.Linea(Color.FromArgb(70, 0, 0, 0)), rc);
            x0 += 16 + (hayTexto ? 8 : 0);
        }
        else if (_icono != null)
        {
            var ri = new Rectangle(x0 - 2, 0, 20, alto);
            if (_espejo)
            {
                var estado = g.Save();
                g.TranslateTransform(ri.X + ri.Width / 2f, 0);
                g.ScaleTransform(-1, 1);
                g.TranslateTransform(-(ri.X + ri.Width / 2f), 0);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString(_icono, Tema.Icono, Pinceles.De(icono), new RectangleF(ri.X, ri.Y + 1, ri.Width, ri.Height), sf);
                g.Restore(estado);
            }
            else TextRenderer.DrawText(g, _icono, Tema.Icono, ri, icono, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            x0 += 16 + (hayTexto ? 8 : 0);
        }
        if (hayTexto)
        {
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x0, 0, Math.Min(anchoTexto + 2, Width - x0), alto), texto, flags | TextFormatFlags.EndEllipsis);
            x0 += anchoTexto;
        }
        if (_menu)
            TextRenderer.DrawText(g, Iconos.Abajo, Tema.IconoPequeno, new Rectangle(x0 + 4, 1, 12, alto), en ? Tema.TextoTenue : Tema.TextoDeshabilitado,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        if (Focused && ShowFocusCues)
        {
            using var anillo = Tema.Redondeado(new RectangleF(2.5f, 2.5f, Width - 5.5f, Height - 5.5f), Tema.Radio - 2);
            g.DrawPath(Pinceles.Linea(_estilo == EstiloBoton.Primario ? Color.White : Tema.Acento, 1.6f), anillo);
        }
    }

    private static LinearGradientBrush CrearHaz(int ancho)
    {
        var b = new LinearGradientBrush(new Rectangle(0, 0, ancho, 10), Color.Transparent, Color.Transparent, 0f);
        b.InterpolationColors = new ColorBlend
        {
            Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(110, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) },
            Positions = new[] { 0f, 0.5f, 1f },
        };
        return b;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _pulso.Detener(); _ruta?.Dispose(); }
        base.Dispose(disposing);
    }
}

// ═════════════════════════════════════════ Casilla ═════════════════════════════════════════

/// <summary>Casilla de verificación redondeada con la marca dibujándose al activarla.</summary>
public class CasillaModerna : CheckBox
{
    private const int Caja = 18, Hueco = 9;
    private readonly Animacion _marca, _hover;

    public CasillaModerna()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        _marca = new Animacion(Invalidate);
        _hover = new Animacion(Invalidate);
        Cursor = Cursors.Hand;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var t = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        return new Size(Caja + Hueco + t.Width + 4, Math.Max(26, t.Height + 6));
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
        if (IsHandleCreated && Visible && FindForm() is { Visible: true }) _marca.Ir(Checked ? 1 : 0, 200);
        else _marca.Fijar(Checked ? 1 : 0);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover.Ir(1, Tema.DuracionHover); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover.Ir(0, Tema.DuracionHover + 60); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaintBackground(PaintEventArgs pevent) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Tema.Calidad(g);
        g.Clear(Pinceles.FondoDe(Parent));
        if (_marca.Destino != (Checked ? 1 : 0)) _marca.Fijar(Checked ? 1 : 0);
        float m = _marca.Valor, h = _hover.Valor;
        bool en = Enabled;
        var caja = new RectangleF(1.5f, (Height - Caja) / 2f, Caja - 1, Caja - 1);
        using (var ruta = Tema.Redondeado(caja, 5))
        {
            var acento = en ? Tema.Acento : Tema.Mezclar(Tema.Acento, Color.White, 0.55f);
            var relleno = Tema.Mezclar(en ? Tema.Superficie : Color.FromArgb(244, 246, 249), acento, Math.Min(1, m * 1.6f));
            var borde = Tema.Mezclar(Tema.Mezclar(Tema.BordeFuerte, Tema.Acento, en ? h * 0.8f : 0), acento, Math.Min(1, m * 1.6f));
            g.FillPath(Pinceles.De(relleno), ruta);
            g.DrawPath(Pinceles.Linea(borde, 1.2f), ruta);
        }
        if (m > 0.01f)
        {
            // La marca se «escribe»: primero el trazo corto, luego el largo.
            var p1 = new PointF(caja.X + 4.2f, caja.Y + 8.8f);
            var p2 = new PointF(caja.X + 7.3f, caja.Y + 11.9f);
            var p3 = new PointF(caja.X + 13f, caja.Y + 5.4f);
            var lapiz = Pinceles.Linea(Color.White, 2f);
            lapiz.StartCap = lapiz.EndCap = LineCap.Round;
            float k1 = Math.Clamp(m / 0.4f, 0, 1), k2 = Math.Clamp((m - 0.4f) / 0.6f, 0, 1);
            var q2 = new PointF(p1.X + (p2.X - p1.X) * k1, p1.Y + (p2.Y - p1.Y) * k1);
            g.DrawLine(lapiz, p1, q2);
            if (k2 > 0) g.DrawLine(lapiz, p2, new PointF(p2.X + (p3.X - p2.X) * k2, p2.Y + (p3.Y - p2.Y) * k2));
            lapiz.StartCap = lapiz.EndCap = LineCap.Flat;
        }
        if (Focused && ShowFocusCues)
        {
            using var anillo = Tema.Redondeado(RectangleF.Inflate(caja, 2.5f, 2.5f), 7);
            g.DrawPath(Pinceles.Linea(Tema.ConAlfa(Tema.Acento, 160), 1.5f), anillo);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(Caja + Hueco, 0, Width - Caja - Hueco, Height),
            en ? Tema.Texto : Tema.TextoDeshabilitado,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }
}

// ═════════════════════════════════════════ Campos ═════════════════════════════════════════

/// <summary>Marco redondeado para un TextBox: borde azul animado al tener el foco.</summary>
public sealed class CampoTexto : Panel
{
    private readonly Animacion _foco;
    public TextBox Caja { get; }

    public CampoTexto(TextBox caja)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Caja = caja;
        _foco = new Animacion(Invalidate);
        caja.BorderStyle = BorderStyle.None;
        caja.Dock = DockStyle.None;
        caja.BackColor = Tema.Superficie;
        caja.ForeColor = Tema.Texto;
        Height = 32;
        MinimumSize = new Size(40, 32);
        BackColor = Tema.Superficie;
        Cursor = Cursors.IBeam;
        Controls.Add(caja);
        caja.GotFocus += (_, _) => _foco.Ir(1, Tema.DuracionHover);
        caja.LostFocus += (_, _) => _foco.Ir(0, Tema.DuracionHover + 60);
        caja.EnabledChanged += (_, _) => { caja.BackColor = caja.Enabled ? Tema.Superficie : Color.FromArgb(244, 246, 249); Invalidate(); };
        Click += (_, _) => caja.Focus();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        int h = Caja.PreferredHeight;
        Caja.SetBounds(10, Math.Max(1, (Height - h) / 2), Math.Max(10, Width - 20), h);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        Tema.Calidad(g);
        g.Clear(Pinceles.FondoDe(Parent));
        float f = _foco.Valor;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var ruta = Tema.Redondeado(r, Tema.Radio - 1);
        g.FillPath(Pinceles.De(Caja.BackColor), ruta);
        g.DrawPath(Pinceles.Linea(Tema.Mezclar(Tema.BordeFuerte, Tema.Acento, f), 1f + f * 0.6f), ruta);
    }
}

/// <summary>Estilo para listas desplegables: elementos más altos y resaltado azul suave.</summary>
public static class EstiloCombo
{
    public static void Aplicar(ComboBox c)
    {
        c.FlatStyle = FlatStyle.Flat;
        c.DrawMode = DrawMode.OwnerDrawFixed;
        c.ItemHeight = 24;
        c.BackColor = Tema.Superficie;
        c.ForeColor = Tema.Texto;
        c.Cursor = Cursors.Hand;
        c.DrawItem += Dibujar;
    }

    private static void Dibujar(object? s, DrawItemEventArgs e)
    {
        if (s is not ComboBox c) return;
        var g = e.Graphics;
        bool edicion = (e.State & DrawItemState.ComboBoxEdit) != 0;
        bool sel = (e.State & DrawItemState.Selected) != 0;
        var r = e.Bounds;
        Color fondo = !c.Enabled ? Color.FromArgb(244, 246, 249)
            : edicion ? (c.Focused ? Tema.AcentoSuave : Tema.Superficie)
            : sel ? Tema.AcentoSuave : Tema.Superficie;
        g.FillRectangle(Pinceles.De(fondo), r);
        if (!edicion && sel) g.FillRectangle(Pinceles.De(Tema.Acento), r.X, r.Y + 4, 3, r.Height - 8);
        if (e.Index < 0) return;
        var texto = c.GetItemText(c.Items[e.Index]);
        var color = !c.Enabled ? Tema.TextoDeshabilitado : (!edicion && sel) ? Tema.AcentoTexto : Tema.Texto;
        TextRenderer.DrawText(g, texto, c.Font, new Rectangle(r.X + (edicion ? 4 : 10), r.Y, r.Width - (edicion ? 6 : 14), r.Height), color,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

// ═════════════════════════════════════════ Tarjeta ═════════════════════════════════════════

/// <summary>Tarjeta blanca redondeada con sombra suave y título con ícono.</summary>
public sealed class PanelTarjeta : Panel
{
    public const int Sombra = 6;
    private const int AltoCabecera = 40;
    private readonly string _titulo, _icono;
    private Control? _contenido;

    public PanelTarjeta(string titulo, string icono)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _titulo = titulo;
        _icono = icono;
        BackColor = Tema.Superficie;   // los controles de adentro heredan el blanco
        Padding = new Padding(Sombra + 14, Sombra + AltoCabecera, Sombra + 14, Sombra + 12);
        AccessibleName = titulo;
        AccessibleRole = AccessibleRole.Grouping;
    }

    /// <summary>Contenido (anclado arriba, con alto automático): la tarjeta toma su alto.</summary>
    public Control Contenido
    {
        set
        {
            _contenido = value;
            value.Dock = DockStyle.Top;
            Controls.Add(value);
            value.SizeChanged += (_, _) => Ajustar();
            Ajustar();
        }
    }

    private void Ajustar() { if (_contenido != null) Height = _contenido.Height + Padding.Vertical; }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        Tema.Calidad(g);
        g.Clear(Pinceles.FondoDe(Parent));
        var r = new RectangleF(Sombra, Sombra - 1, Width - Sombra * 2, Height - Sombra * 2);
        Tema.Sombra(g, r, Tema.RadioTarjeta, 5, 26, 1.5f);
        using (var ruta = Tema.Redondeado(r, Tema.RadioTarjeta))
        {
            g.FillPath(Pinceles.De(Tema.Superficie), ruta);
            g.DrawPath(Pinceles.Linea(Tema.Borde), ruta);
        }
        // Cabecera: ícono en un cuadrito azul suave + título.
        var ri = new RectangleF(r.X + 14, r.Y + 12, 24, 24);
        using (var cuadro = Tema.Redondeado(ri, 6)) g.FillPath(Pinceles.De(Tema.AcentoSuave), cuadro);
        TextRenderer.DrawText(g, _icono, Tema.IconoPequeno, Rectangle.Round(ri), Tema.Acento,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, _titulo, Tema.TituloTarjeta, new Rectangle((int)ri.Right + 10, (int)ri.Y, (int)(r.Right - ri.Right - 20), (int)ri.Height),
            Tema.Texto, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

// ═════════════════════════════════════════ Progreso ═════════════════════════════════════════

/// <summary>
/// Barra de progreso indeterminada: un tramo con degradado que recorre la pista con aceleración suave.
/// Inactiva no dibuja nada (o solo una línea fina, si <see cref="LineaInactiva"/>): no mueve el diseño.
/// </summary>
public sealed class BarraProgresoAnimada : Control
{
    private readonly Bucle _bucle;
    private bool _activa;
    private LinearGradientBrush? _tramo;
    private int _anchoTramo;

    public bool LineaInactiva { get; set; }
    public bool MostrarPista { get; set; } = true;

    public BarraProgresoAnimada()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        _bucle = new Bucle(Invalidate);
        AccessibleRole = AccessibleRole.ProgressBar;
        AccessibleName = "Trabajando";
    }

    public bool Activa
    {
        get => _activa;
        set
        {
            if (_activa == value) return;
            _activa = value;
            if (value && SeVe) _bucle.Iniciar(); else _bucle.Detener();
            Invalidate();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        // El reloj solo corre si está activa Y se ve.
        if (_activa && SeVe) _bucle.Iniciar(); else _bucle.Detener();
    }

    private bool SeVe => Visible || Animador.TiempoFijo.HasValue;   // (en pruebas se dibuja sin mostrar la ventana)

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Pinceles.FondoDe(Parent));
        int w = Width, h = Height;
        if (!_activa)
        {
            if (LineaInactiva) g.FillRectangle(Pinceles.De(Tema.Borde), 0, h - 1, w, 1);
            return;
        }
        float radio = h / 2f;
        if (MostrarPista)
        {
            if (h >= 5) { using var pista = Tema.Redondeado(new RectangleF(0, 0, w, h), radio); g.FillPath(Pinceles.De(Tema.AcentoSuave), pista); }
            else g.FillRectangle(Pinceles.De(Tema.AcentoSuave), 0, 0, w, h);
        }
        int ancho = Math.Max(40, (int)(w * 0.38f));
        if (_tramo == null || _anchoTramo != ancho)
        {
            _tramo?.Dispose();
            _anchoTramo = ancho;
            _tramo = new LinearGradientBrush(new Rectangle(0, 0, ancho, Math.Max(1, h)), Color.Transparent, Color.Transparent, 0f)
            {
                InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Tema.ConAlfa(Tema.Acento, 0), Tema.Acento, Color.FromArgb(14, 165, 233), Tema.ConAlfa(Color.FromArgb(14, 165, 233), 0) },
                    Positions = new[] { 0f, 0.35f, 0.75f, 1f },
                },
            };
        }
        // Recorre la pista de izquierda a derecha, acelerando y frenando (como la barra de Windows 11).
        float t = Curvas.EntradaSalida(_bucle.Fase(1500));
        float x = -ancho + (w + ancho) * t;
        _tramo.ResetTransform();
        _tramo.TranslateTransform(x, 0);
        var clip = g.Clip;
        if (h >= 5)
        {
            using var pista = Tema.Redondeado(new RectangleF(0, 0, w, h), radio);
            g.SetClip(pista);
        }
        g.FillRectangle(_tramo, x, 0, ancho, h);
        g.Clip = clip;
        clip.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _bucle.Detener(); _tramo?.Dispose(); }
        base.Dispose(disposing);
    }
}

// ═════════════════════════════════════════ Barra de estado ═════════════════════════════════════════

/// <summary>Barra inferior: punto de estado (verde en reposo, azul latiendo si trabaja), texto y progreso.</summary>
public sealed class BarraEstadoModerna : Panel
{
    private readonly Bucle _pulso;
    private bool _ocupado;

    public BarraEstadoModerna()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _pulso = new Bucle(() => Invalidate(new Rectangle(0, 0, 34, Height)));
        Dock = DockStyle.Bottom;
        Height = 32;
        Padding = new Padding(34, 4, 14, 4);
        BackColor = Tema.Superficie;
    }

    public bool Ocupado
    {
        get => _ocupado;
        set { if (_ocupado == value) return; _ocupado = value; if (value) _pulso.Iniciar(); else _pulso.Detener(); Invalidate(); }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.FillRectangle(Pinceles.De(Tema.Borde), 0, 0, Width, 1);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = 18, cy = Height / 2f + 0.5f;
        if (_ocupado)
        {
            float f = _pulso.Fase(1200);
            float r = 4 + 7 * Curvas.SalidaCubica(f);
            g.FillEllipse(Pinceles.De(Tema.ConAlfa(Tema.Acento, (int)(110 * (1 - f)))), cx - r, cy - r, r * 2, r * 2);
            g.FillEllipse(Pinceles.De(Tema.Acento), cx - 4, cy - 4, 8, 8);
        }
        else
        {
            g.FillEllipse(Pinceles.De(Tema.ConAlfa(Tema.Exito, 45)), cx - 7, cy - 7, 14, 14);
            g.FillEllipse(Pinceles.De(Tema.Exito), cx - 4, cy - 4, 8, 8);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _pulso.Detener();
        base.Dispose(disposing);
    }
}

// ═════════════════════════════════════════ Encabezado ═════════════════════════════════════════

/// <summary>
/// Encabezado de la ventana: degradado azul profundo con un destello que lo cruza de vez en cuando,
/// el logo, el nombre, el contexto (escritorio o documento) y una «píldora» con el estado del escáner.
/// Mientras se escanea o se reconoce texto el destello se repite y la píldora late.
/// </summary>
public sealed class Encabezado : Control
{
    private const int DuracionDestello = 1700;
    private readonly Bitmap _logo = Logo.Dibujar(38);
    private readonly Bucle _bucle;
    private readonly System.Windows.Forms.Timer _espera = new() { Interval = 9000 };
    private Bitmap? _fondo;
    private LinearGradientBrush? _haz;
    private string _subtitulo = "", _chip = "", _chipIcono = Iconos.Escaner;
    private bool _ocupado, _chipOk = true;

    public Encabezado()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Dock = DockStyle.Top;
        Height = 62;
        _bucle = new Bucle(Invalidate);
        _espera.Tick += (_, _) => { _espera.Stop(); Destello(); };
        AccessibleRole = AccessibleRole.TitleBar;
        AccessibleName = "EscanerPro";
    }

    public string Subtitulo
    {
        get => _subtitulo;
        set { if (_subtitulo == value) return; _subtitulo = value; _fondo?.Dispose(); _fondo = null; Invalidate(); }
    }

    /// <summary>Texto de la píldora (escáner elegido o actividad en curso).</summary>
    public void Estado(string texto, string icono, bool ok)
    {
        if (_chip == texto && _chipIcono == icono && _chipOk == ok) return;
        _chip = texto; _chipIcono = icono; _chipOk = ok;
        AccessibleDescription = texto;
        Invalidate();
    }

    public bool Ocupado
    {
        get => _ocupado;
        set
        {
            if (_ocupado == value) return;
            _ocupado = value;
            if (value) { _espera.Stop(); if (!_bucle.Activo) _bucle.Iniciar(); }
            Invalidate();
        }
    }

    /// <summary>Lanza una pasada del destello.</summary>
    public void Destello()
    {
        if (!Tema.Animaciones && !_ocupado) return;
        if (_bucle.Activo) return;
        _bucle.Iniciar();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _espera.Interval = 1200;   // primera pasada poco después de abrir
        _espera.Start();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _fondo?.Dispose();
        _fondo = null;
    }

    private Bitmap CrearFondo()
    {
        var b = new Bitmap(Math.Max(1, Width), Math.Max(1, Height), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(b);
        Tema.Calidad(g);
        var r = new Rectangle(0, 0, b.Width, b.Height);
        using (var deg = new LinearGradientBrush(r, Tema.EncabezadoA, Tema.EncabezadoC, 0f))
        {
            deg.InterpolationColors = new ColorBlend
            {
                Colors = new[] { Tema.EncabezadoA, Tema.EncabezadoB, Tema.EncabezadoC },
                Positions = new[] { 0f, 0.55f, 1f },
            };
            g.FillRectangle(deg, r);
        }
        // Formas suaves de luz (decoración) a la derecha.
        using (var luz = new SolidBrush(Color.FromArgb(14, 255, 255, 255)))
        {
            g.FillEllipse(luz, b.Width - 260, -120, 300, 260);
            g.FillEllipse(luz, b.Width - 470, 18, 180, 180);
            g.FillEllipse(luz, b.Width * 0.42f, -150, 220, 220);
        }
        // Líneas de escaneo muy tenues.
        using (var linea = new Pen(Color.FromArgb(10, 255, 255, 255)))
            for (int y = 6; y < b.Height; y += 6) g.DrawLine(linea, b.Width * 0.55f, y, b.Width, y);
        // Brillo superior y borde inferior.
        using (var brillo = new LinearGradientBrush(new Rectangle(0, 0, b.Width, b.Height / 2 + 1), Color.FromArgb(30, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
            g.FillRectangle(brillo, 0, 0, b.Width, b.Height / 2);
        using (var borde = new SolidBrush(Color.FromArgb(60, 0, 0, 0))) g.FillRectangle(borde, 0, b.Height - 1, b.Width, 1);

        g.DrawImage(_logo, 18, (b.Height - _logo.Height) / 2);
        int xt = 18 + _logo.Width + 12;
        bool conSub = _subtitulo.Length > 0;
        var tam = TextRenderer.MeasureText(g, "EscanerPro", Tema.TituloApp, Size.Empty, TextFormatFlags.NoPadding);
        int yt = conSub ? b.Height / 2 - tam.Height + 3 : (b.Height - tam.Height) / 2;
        TextRenderer.DrawText(g, "EscanerPro", Tema.TituloApp, new Point(xt, yt), Color.White, Color.Empty, TextFormatFlags.NoPadding);
        if (conSub)
            TextRenderer.DrawText(g, _subtitulo, Tema.Subtitulo, new Rectangle(xt + 1, b.Height / 2 + 4, Math.Max(10, b.Width / 2 - xt), 20),
                Color.FromArgb(199, 216, 255), TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        return b;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        _fondo ??= CrearFondo();
        g.DrawImageUnscaled(_fondo, 0, 0);
        Tema.Calidad(g);

        // Destello diagonal.
        long tr = _bucle.Transcurrido;
        if (_bucle.Activo)
        {
            int ciclo = DuracionDestello + (_ocupado ? 250 : 0);
            if (tr >= ciclo)
            {
                if (_ocupado) { _bucle.Reiniciar(); tr = 0; }
                else { _bucle.Detener(); if (Tema.Animaciones) { _espera.Interval = 9000; _espera.Start(); } }
            }
            if (_bucle.Activo && tr < DuracionDestello)
            {
                const int ancho = 220;
                _haz ??= new LinearGradientBrush(new Rectangle(0, 0, ancho, 10), Color.Transparent, Color.Transparent, 0f)
                {
                    InterpolationColors = new ColorBlend
                    {
                        Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(_ocupado ? 46 : 34, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) },
                        Positions = new[] { 0f, 0.5f, 1f },
                    },
                };
                float t = Curvas.EntradaSalida(tr / (float)DuracionDestello);
                float x = -ancho - 60 + (Width + ancho + 120) * t;
                var estado = g.Save();
                g.TranslateTransform(x, 0);
                using (var inclinar = new Matrix(1, 0, -0.45f, 1, 0, 0)) g.MultiplyTransform(inclinar);
                g.FillRectangle(_haz, 0, -10, ancho, Height + 20);
                g.Restore(estado);
            }
        }

        // Píldora de estado a la derecha.
        if (_chip.Length > 0)
        {
            const TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            int anchoTexto = Math.Min(320, TextRenderer.MeasureText(g, _chip, Tema.SemiboldPequena, new Size(int.MaxValue, 40), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + 4);
            int w = 14 + 10 + 8 + 18 + 8 + anchoTexto + 14, h = 32;
            var r = new RectangleF(Width - w - 18, (Height - h) / 2f, w, h);
            using (var ruta = Tema.Redondeado(r, h / 2f))
            {
                g.FillPath(Pinceles.De(Color.FromArgb(_ocupado ? 44 : 30, 255, 255, 255)), ruta);
                g.DrawPath(Pinceles.Linea(Color.FromArgb(55, 255, 255, 255)), ruta);
            }
            float cx = r.X + 14 + 5, cy = r.Y + h / 2f;
            var punto = _ocupado ? Color.FromArgb(125, 211, 252) : _chipOk ? Color.FromArgb(74, 222, 128) : Color.FromArgb(251, 191, 36);
            if (_ocupado)
            {
                float fase = (Animador.Ahora % 1200) / 1200f;
                float rr = 4 + 6 * Curvas.SalidaCubica(fase);
                g.FillEllipse(Pinceles.De(Tema.ConAlfa(punto, (int)(140 * (1 - fase)))), cx - rr, cy - rr, rr * 2, rr * 2);
            }
            g.FillEllipse(Pinceles.De(punto), cx - 4, cy - 4, 8, 8);
            var ri = new Rectangle((int)(cx + 5 + 8), (int)r.Y, 18, h);
            TextRenderer.DrawText(g, _chipIcono, Tema.IconoPequeno, ri, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, _chip, Tema.SemiboldPequena, new Rectangle(ri.Right + 8, (int)r.Y, anchoTexto + 2, h), Color.White, f | TextFormatFlags.VerticalCenter);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _bucle.Detener(); _espera.Dispose(); _fondo?.Dispose(); _haz?.Dispose(); _logo.Dispose(); }
        base.Dispose(disposing);
    }
}

// ═════════════════════════════════════════ Notificación ═════════════════════════════════════════

public enum TipoAviso { Exito, Info, Advertencia, Error }

/// <summary>
/// Aviso flotante («toast») abajo a la derecha: entra deslizándose, muestra el tiempo restante con una
/// línea fina y se va solo. Clic para cerrarlo. No roba el foco del teclado.
/// </summary>
public sealed class Notificacion : Control
{
    private const int Ancho = 380, MargenX = 18, MargenY = 14;
    private readonly Animacion _entrada;
    private readonly Bucle _vida;
    private string _titulo = "", _detalle = "";
    private TipoAviso _tipo;
    private int _duracion = 3500;
    private bool _saliendo;
    private Control? _anfitrion;

    /// <summary>Espacio que se deja abajo (la barra de estado).</summary>
    public int MargenInferior { get; set; } = 32;

    public Notificacion()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Visible = false;
        Cursor = Cursors.Hand;
        Size = new Size(Ancho, 66);
        _entrada = new Animacion(Reubicar);
        _entrada.Terminada += () => { if (_saliendo && _entrada.Valor <= 0.001f) { Visible = false; _vida!.Detener(); } };
        _vida = new Bucle(() =>
        {
            if (_vida!.Transcurrido >= _duracion && !_saliendo) Ocultar();
            else Invalidate(new Rectangle(0, Height - 4, Width, 4));
        });
        AccessibleRole = AccessibleRole.Alert;
        Click += (_, _) => Ocultar();
    }

    public void Mostrar(Control anfitrion, string titulo, string? detalle, TipoAviso tipo, int ms = 3600)
    {
        if (_anfitrion != anfitrion)
        {
            if (_anfitrion != null) _anfitrion.Resize -= AlCambiarTamano;
            _anfitrion = anfitrion;
            anfitrion.Controls.Add(this);
            anfitrion.Resize += AlCambiarTamano;
        }
        _titulo = titulo;
        _detalle = detalle ?? "";
        _tipo = tipo;
        _duracion = ms;
        AccessibleName = titulo;
        AccessibleDescription = _detalle;
        int alto = _detalle.Length == 0 ? 54 : 70;
        if (Height != alto) Height = alto;
        using (var ruta = Tema.Redondeado(new RectangleF(0, 0, Width, Height), 11)) Region = new Region(ruta);
        bool yaVisible = Visible && !_saliendo;
        _saliendo = false;
        Visible = true;
        BringToFront();
        if (!yaVisible) { _entrada.Fijar(0); _entrada.Ir(1, Tema.DuracionEntrada + 60, Curvas.SalidaAtras); }
        else _entrada.Ir(1, Tema.DuracionEntrada);
        _vida.Detener();
        _vida.Iniciar();
        Invalidate();
    }

    public void Ocultar()
    {
        if (!Visible || _saliendo) return;
        _saliendo = true;
        _entrada.Ir(0, Tema.DuracionSalida, Curvas.EntradaCubica);
    }

    private void AlCambiarTamano(object? s, EventArgs e) => Reubicar();

    private void Reubicar()
    {
        if (_anfitrion == null) return;
        float v = _entrada.Valor;
        var area = _anfitrion.ClientSize;
        int x = area.Width - Width - MargenX, y = area.Height - MargenInferior - Height - MargenY;
        // Entra desde abajo; al irse se desliza hacia la derecha.
        Location = _saliendo
            ? new Point(x + (int)((1 - v) * (Width + MargenX)), y)
            : new Point(x, y + (int)((1 - v) * 36));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Tema.Calidad(g);
        var fondo = Color.FromArgb(24, 32, 48);
        g.Clear(fondo);
        using (var ruta = Tema.Redondeado(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 11))
            g.DrawPath(Pinceles.Linea(Color.FromArgb(60, 255, 255, 255)), ruta);
        var (color, icono) = _tipo switch
        {
            TipoAviso.Exito => (Color.FromArgb(34, 197, 94), Iconos.Ok),
            TipoAviso.Advertencia => (Color.FromArgb(245, 158, 11), Iconos.Info),
            TipoAviso.Error => (Color.FromArgb(239, 68, 68), Iconos.Error),
            _ => (Color.FromArgb(59, 130, 246), Iconos.Info),
        };
        var rc = new RectangleF(16, (Height - 32) / 2f - 1, 32, 32);
        g.FillEllipse(Pinceles.De(Tema.ConAlfa(color, 50)), RectangleF.Inflate(rc, 3, 3));
        g.FillEllipse(Pinceles.De(color), rc);
        TextRenderer.DrawText(g, icono, Tema.Icono, Rectangle.Round(rc), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        int xt = 62, wt = Width - xt - 16;
        const TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        if (_detalle.Length == 0)
            TextRenderer.DrawText(g, _titulo, Tema.Semibold, new Rectangle(xt, 0, wt, Height - 2), Color.White, f | TextFormatFlags.VerticalCenter);
        else
        {
            TextRenderer.DrawText(g, _titulo, Tema.Semibold, new Rectangle(xt, 14, wt, 20), Color.White, f);
            TextRenderer.DrawText(g, _detalle, Tema.Pequena, new Rectangle(xt, 36, wt, 20), Color.FromArgb(203, 213, 225), f | TextFormatFlags.PathEllipsis);
        }
        // Tiempo restante.
        if (_vida.Activo)
        {
            float resto = 1 - Math.Clamp(_vida.Transcurrido / (float)_duracion, 0, 1);
            g.FillRectangle(Pinceles.De(Tema.ConAlfa(color, 200)), 10, Height - 3, (Width - 20) * resto, 2);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _vida.Detener(); if (_anfitrion != null) _anfitrion.Resize -= AlCambiarTamano; }
        base.Dispose(disposing);
    }
}

// ═════════════════════════════════════════ Transición entre vistas ═════════════════════════════════════════

/// <summary>
/// Fundido con deslizamiento al cambiar de vista (escritorio ↔ editor): se toma una imagen de la vista
/// anterior y de la nueva y se cruzan durante ~230 ms encima del área; luego la capa desaparece.
/// </summary>
public sealed class Transicion : Control
{
    private readonly Bitmap _viejo, _nuevo;
    private readonly int _direccion;
    private readonly Animacion _a;
    private readonly ImageAttributes _atributos = new();
    private readonly ColorMatrix _matriz = new();

    private Transicion(Bitmap viejo, Bitmap nuevo, int direccion)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        _viejo = viejo;
        _nuevo = nuevo;
        _direccion = direccion;
        _a = new Animacion(Invalidate);
        _a.Terminada += Terminar;
    }

    /// <summary>Hace <paramref name="cambio"/> (mostrar/ocultar vistas) dentro de <paramref name="area"/> con animación.</summary>
    public static void Ejecutar(Control area, Action cambio, int direccion)
    {
        foreach (var vieja in area.Controls.OfType<Transicion>().ToList()) vieja.Terminar();
        var form = area.FindForm();
        if (!Tema.Animaciones || !area.IsHandleCreated || !area.Visible || form is not { Visible: true } || form.WindowState == FormWindowState.Minimized
            || area.Width < 20 || area.Height < 20)
        {
            cambio();
            return;
        }
        Bitmap? viejo = Capturar(area);
        cambio();
        if (viejo == null) return;
        area.PerformLayout();
        Bitmap? nuevo = Capturar(area);
        if (nuevo == null) { viejo.Dispose(); return; }
        var t = new Transicion(viejo, nuevo, direccion) { Bounds = area.ClientRectangle, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
        area.Controls.Add(t);
        t.BringToFront();
        t._a.Ir(1, Tema.DuracionTransicion, Curvas.SalidaCubica);
    }

    /// <summary>Solo para pruebas: dibuja la transición en un punto concreto (0..1).</summary>
    public static Bitmap Cuadro(Bitmap viejo, Bitmap nuevo, int direccion, float progreso)
    {
        using var t = new Transicion(viejo, nuevo, direccion) { Size = viejo.Size };
        var b = new Bitmap(viejo.Width, viejo.Height);
        using var g = Graphics.FromImage(b);
        t.Dibujar(g, Curvas.SalidaCubica(progreso));
        return b;
    }

    private static Bitmap? Capturar(Control area)
    {
        try
        {
            var b = new Bitmap(area.ClientSize.Width, area.ClientSize.Height, PixelFormat.Format32bppPArgb);
            area.DrawToBitmap(b, new Rectangle(Point.Empty, area.ClientSize));
            return b;
        }
        catch { return null; }
    }

    protected override void OnPaint(PaintEventArgs e) => Dibujar(e.Graphics, _a.Valor);

    private void Dibujar(Graphics g, float p)
    {
        g.CompositingQuality = CompositingQuality.HighSpeed;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.Clear(Tema.Fondo);
        int desplNuevo = (int)(_direccion * (1 - p) * 40);
        g.DrawImageUnscaled(_nuevo, desplNuevo, 0);
        float alfa = 1 - p;
        if (alfa > 0.01f)
        {
            _matriz.Matrix33 = alfa;
            _atributos.SetColorMatrix(_matriz);
            int desplViejo = (int)(-_direccion * p * 16);
            g.DrawImage(_viejo, new Rectangle(desplViejo, 0, _viejo.Width, _viejo.Height), 0, 0, _viejo.Width, _viejo.Height, GraphicsUnit.Pixel, _atributos);
        }
    }

    private void Terminar()
    {
        if (IsDisposed) return;
        Parent?.Controls.Remove(this);
        Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _viejo.Dispose(); _nuevo.Dispose(); _atributos.Dispose(); }
        base.Dispose(disposing);
    }
}

// ═════════════════════════════════════════ Mensaje de vista vacía ═════════════════════════════════════════

/// <summary>
/// Vista vacía con un ícono grande en un círculo, un titular (primer párrafo de <see cref="Control.Text"/>)
/// y el resto del texto como explicación.
/// </summary>
public sealed class MensajeVacio : Label
{
    public string Icono { get; set; } = Iconos.Documento;

    public MensajeVacio()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Tema.Calidad(g);
        g.Clear(BackColor);
        var partes = Text.Split("\n\n", 2);
        string titular = partes[0], resto = partes.Length > 1 ? partes[1] : "";
        int ancho = Math.Min(560, Width - 40);
        if (ancho < 60) return;
        const TextFormatFlags f = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var tTit = TextRenderer.MeasureText(g, titular, Tema.TituloTarjeta, new Size(ancho, 0), f);
        var tRes = resto.Length > 0 ? TextRenderer.MeasureText(g, resto, Tema.Normal, new Size(ancho, 0), f) : Size.Empty;
        const int circulo = 76;
        int total = circulo + 22 + tTit.Height + (resto.Length > 0 ? 10 + tRes.Height : 0);
        int y = Math.Max(10, (Height - total) / 2 - 10);
        var rc = new RectangleF((Width - circulo) / 2f, y, circulo, circulo);
        g.FillEllipse(Pinceles.De(Tema.Mezclar(BackColor, Tema.Acento, 0.10f)), RectangleF.Inflate(rc, 10, 10));
        g.FillEllipse(Pinceles.De(Tema.Superficie), rc);
        g.DrawEllipse(Pinceles.Linea(Tema.Borde), rc);
        TextRenderer.DrawText(g, Icono, Tema.IconoGrande, Rectangle.Round(rc), Tema.Acento, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        y += circulo + 22;
        TextRenderer.DrawText(g, titular, Tema.TituloTarjeta, new Rectangle((Width - ancho) / 2, y, ancho, tTit.Height), Tema.Texto, f);
        if (resto.Length > 0)
            TextRenderer.DrawText(g, resto, Tema.Normal, new Rectangle((Width - ancho) / 2, y + tTit.Height + 10, ancho, tRes.Height + 4), Tema.TextoSecundario, f);
    }
}

/// <summary>Cabecera con la ruta de la carpeta como «migas de pan» (Documentos › Escaneos).</summary>
public sealed class CabeceraRuta : Label
{
    public CabeceraRuta()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.FillRectangle(Pinceles.De(Tema.Borde), 0, Height - 1, Width, 1);
        var ri = new Rectangle(14, 0, 20, Height);
        TextRenderer.DrawText(g, Iconos.AbrirCarpeta, Tema.Icono, ri, Tema.Acento, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        var partes = Text.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        int x = ri.Right + 10;
        const TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        // Se muestran las últimas carpetas que quepan; la última, resaltada.
        var visibles = new List<string>();
        int disponible = Width - x - 14, usado = 0;
        for (int i = partes.Length - 1; i >= 0; i--)
        {
            int w = TextRenderer.MeasureText(g, partes[i], i == partes.Length - 1 ? Tema.Semibold : Tema.Normal, Size.Empty, f).Width + 26;
            if (usado + w > disponible && visibles.Count > 0) { visibles.Insert(0, "…"); break; }
            visibles.Insert(0, partes[i]);
            usado += w;
        }
        for (int i = 0; i < visibles.Count; i++)
        {
            bool ultima = i == visibles.Count - 1;
            var fuente = ultima ? Tema.Semibold : Tema.Normal;
            int w = TextRenderer.MeasureText(g, visibles[i], fuente, Size.Empty, f).Width;
            TextRenderer.DrawText(g, visibles[i], fuente, new Rectangle(x, 0, Math.Min(w + 2, Width - x), Height), ultima ? Tema.Texto : Tema.TextoTenue, f | TextFormatFlags.EndEllipsis);
            x += w;
            if (!ultima)
            {
                TextRenderer.DrawText(g, "", Tema.IconoPequeno, new Rectangle(x + 4, 1, 18, Height), Tema.TextoTenue, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                x += 26;
            }
        }
    }
}
