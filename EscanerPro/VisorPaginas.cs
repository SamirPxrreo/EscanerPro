using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace EscanerPro;

/// <summary>Animaciones que el visor dibuja encima de la página (al escanear o reconocer texto).</summary>
public enum EfectoVisor { Ninguno, Escaneo, Ocr }

/// <summary>
/// Visor y editor de páginas (como el PageView de PaperPort): dibuja directamente la imagen de la
/// página que ya está en memoria y, encima, los elementos agregados (firmas, texto, resaltado…),
/// que se pueden seleccionar, mover, estirar y borrar.
///   • Rueda: desplaza. Ctrl+rueda: zoom. Doble clic en zona vacía: «página completa» / «ancho».
///   • RePág / AvPág (o rueda al llegar al borde): página anterior / siguiente.
///   • Supr: borra el elemento seleccionado. Flechas: lo mueven. Esc: vuelve a «Seleccionar».
/// </summary>
public sealed class VisorPaginas : Panel
{
    private const int Margen = 16;
    private const int TamAsa = 9;
    private Bitmap? _imagen;              // no es propia: la maneja la caché de la ventana
    private Bitmap? _escalada;            // copia ya escalada al tamaño de pantalla (pintar rápido)
    private Size _tamEscalada;
    private float _zoom = 1f;             // 1 = página completa
    private bool _ajustarAncho;
    private string _rotulo = "";
    private string? _aviso;
    private int _toquesBorde;

    // ── Edición ──
    private CapaAnotaciones? _capa;
    private Anotacion? _sel;
    private Herramienta _herramienta = Herramienta.Seleccionar;
    private enum Arrastre { Ninguno, Mover, Asa, Crear, Trazo, Desplazar, SeleccionTexto }
    private Arrastre _arrastre;
    private int _asa;                     // 0..7: esquinas y lados
    private PointF _inicio;               // en proporción de la página
    private RectangleF _cajaInicio;
    private Point _inicioPantalla, _scrollInicio;
    private RectangleF _nueva;            // rectángulo que se está dibujando
    private readonly List<PointF> _trazo = new();
    private List<Anotacion>? _antesDeArrastrar; // estado previo, para deshacer (solo si cambia algo)
    private bool _empujando;                  // flechas: un solo registro por pulsación sostenida
    private TextBox? _editorTexto;
    private AnotTexto? _textoEditado;

    // ── Texto reconocido (seleccionar / editar) ──
    private TextoPagina? _textoSel;           // a qué texto se refiere la selección
    private int _selIni = -1, _selFin = -1;   // índices de palabras (orden de lectura); −1 = nada
    private int _ancla = -1;
    private Point _inicioSeleccion;
    private CapaAnotaciones? _capaPedida;     // TextoNecesario ya se pidió para esta página
    private long _ultimoDobleClic;            // para detectar el triple clic
    private Point _puntoDobleClic;
    private ContextMenuStrip? _menuTexto;
    private int _lineaBajo = -1;              // «Editar texto»: línea bajo el ratón
    private AnotTextoEditado? _editadoBajo;
    private LineaOcr? _lineaEditada;          // línea que se está editando (nueva)
    private AnotTextoEditado? _editadoActual; // reemplazo que se está editando (existente)

    // ── Efectos ──
    private System.Windows.Forms.Timer? _timerEfecto;
    private EfectoVisor _efecto;
    private readonly Stopwatch _relojEfecto = new();
    private Rectangle _zonaEfectoAnterior;
    private int _cicloEfecto = -1;
    /// <summary>Solo para pruebas: fija el tiempo (segundos) del efecto en vez de usar el reloj.</summary>
    internal double? TiempoEfectoFijo;

    public Color ColorActual = Color.Black;
    public float GrosorActual = 0.003f;
    public float TamTextoActual = 0.016f;

    /// <summary>−1 = página anterior, +1 = página siguiente.</summary>
    public event Action<int>? CambiarPagina;
    /// <summary>Se agregó, movió o borró algo.</summary>
    public event Action? Editado;
    /// <summary>Cambió el elemento seleccionado o la herramienta (para actualizar la barra).</summary>
    public event Action? SeleccionCambiada;
    /// <summary>Clic derecho sobre un elemento.</summary>
    public event Action<Anotacion, Point>? MenuElemento;
    /// <summary>
    /// Las herramientas de texto necesitan el texto reconocido de la página y la capa actual no lo
    /// tiene (<see cref="CapaAnotaciones.Texto"/> es null). Se avisa una vez por página: el anfitrión
    /// reconoce el texto, lo pone en <see cref="Capa"/>.Texto y llama a <see cref="TextoListo"/>.
    /// </summary>
    public event EventHandler? TextoNecesario;

    public VisorPaginas()
    {
        DoubleBuffered = true;
        AutoScroll = true;
        BackColor = Color.FromArgb(82, 86, 89);
        TabStop = true;
        SetStyle(ControlStyles.Selectable, true);
    }

    public Anotacion? Seleccionado => _sel;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Herramienta Herramienta
    {
        get => _herramienta;
        set
        {
            TerminarTexto();
            bool eraDeTexto = EsHerramientaDeTexto(_herramienta);
            _herramienta = value;
            if (value != Herramienta.Seleccionar) _sel = null;
            if (value != Herramienta.SeleccionarTexto) LimpiarSeleccionTexto();
            _lineaBajo = -1; _editadoBajo = null;
            Cursor = value switch
            {
                Herramienta.Seleccionar or Herramienta.SeleccionarTexto or Herramienta.EditarTexto => Cursors.Default,
                Herramienta.Texto => Cursors.IBeam,
                _ => Cursors.Cross,
            };
            // Al volver a elegir una herramienta de texto se puede pedir de nuevo (por si antes falló).
            if (!eraDeTexto) _capaPedida = null;
            Invalidate();
            SeleccionCambiada?.Invoke();
            PedirTextoSiFalta();
        }
    }

    private static bool EsHerramientaDeTexto(Herramienta h) => h is Herramienta.SeleccionarTexto or Herramienta.EditarTexto;

    /// <summary>La capa (elementos y texto reconocido) de la página mostrada.</summary>
    public CapaAnotaciones? Capa => _capa;

    /// <summary>Llamar cuando se haya puesto el texto reconocido en <see cref="Capa"/>.Texto.</summary>
    public void TextoListo()
    {
        LimpiarSeleccionTexto();
        _lineaBajo = -1; _editadoBajo = null;
        Invalidate();
    }

    private void PedirTextoSiFalta()
    {
        if (!EsHerramientaDeTexto(_herramienta) || _capa == null || _imagen == null) return;
        if (_capa.Texto != null || ReferenceEquals(_capaPedida, _capa)) return;
        _capaPedida = _capa;
        TextoNecesario?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Muestra una imagen (o un aviso si es null) con sus elementos. volverArriba: al cambiar de página.</summary>
    public void Mostrar(Bitmap? imagen, string rotulo, bool volverArriba, string? aviso = null, CapaAnotaciones? capa = null)
    {
        TerminarTexto();
        bool mismaImagen = ReferenceEquals(imagen, _imagen);
        if (!ReferenceEquals(capa, _capa)) { _sel = null; LimpiarSeleccionTexto(); _lineaBajo = -1; _editadoBajo = null; SeleccionCambiada?.Invoke(); }
        _capa = capa;
        _imagen = imagen;
        _rotulo = rotulo;
        _aviso = aviso;
        _toquesBorde = 0;
        if (!mismaImagen) { _escalada?.Dispose(); _escalada = null; }
        Recalcular();
        if (volverArriba) AutoScrollPosition = Point.Empty;
        Invalidate();
        PedirTextoSiFalta();
    }

    public void Olvidar(Bitmap b)
    {
        if (!ReferenceEquals(b, _imagen)) return;
        _imagen = null;
        _escalada?.Dispose(); _escalada = null;
        Invalidate();
    }

    /// <summary>Agrega un elemento (ya ubicado) y lo deja seleccionado.</summary>
    public void Agregar(Anotacion a)
    {
        if (_capa == null) return;
        _capa.Recordar();
        _capa.Items.Add(a);
        Herramienta = Herramienta.Seleccionar;
        _sel = a;
        Invalidate();
        Editado?.Invoke();
        SeleccionCambiada?.Invoke();
    }

    public void BorrarSeleccion()
    {
        if (_capa == null || _sel == null) return;
        _capa.Recordar();
        _capa.Items.Remove(_sel);
        _sel = null;
        Invalidate();
        Editado?.Invoke();
        SeleccionCambiada?.Invoke();
    }

    /// <summary>Cambia algo del elemento seleccionado (color, tamaño…) dejando registro para deshacer.</summary>
    public void ModificarSeleccion(Action<Anotacion> cambio)
    {
        if (_capa == null || _sel == null) return;
        _capa.Recordar();
        // Recordar() guarda copias; el elemento vivo sigue siendo _sel.
        cambio(_sel);
        if (_sel is AnotTexto t) t.AjustarCaja(PaginaRef());
        if (_sel is AnotTextoEditado te) te.Ajustar();
        Invalidate();
        Editado?.Invoke();
    }

    public void TraerAlFrente()
    {
        if (_capa == null || _sel == null) return;
        _capa.Recordar();
        _capa.Items.Remove(_sel); _capa.Items.Add(_sel);
        Invalidate(); Editado?.Invoke();
    }

    public bool PuedeDeshacer => _capa?.PuedeDeshacer == true;
    public void Deshacer()
    {
        if (_capa == null || !_capa.PuedeDeshacer) return;
        TerminarTexto();
        _capa.Deshacer();
        _sel = null;
        _editadoBajo = null;
        Invalidate();
        Editado?.Invoke();
        SeleccionCambiada?.Invoke();
    }

    /// <summary>Centro de la parte visible de la página, en proporción (para ubicar lo que se inserta).</summary>
    public PointF CentroVisible()
    {
        var p = RectPagina();
        if (p.Width <= 0) return new PointF(0.5f, 0.5f);
        var v = RectangleF.Intersect(p, ClientRectangle);
        if (v.IsEmpty) return new PointF(0.5f, 0.5f);
        return new PointF((v.X + v.Width / 2 - p.X) / p.Width, (v.Y + v.Height / 2 - p.Y) / p.Height);
    }

    /// <summary>Proporción alto/ancho de la página mostrada.</summary>
    public float Aspecto => _imagen == null ? 1.294f : (float)_imagen.Height / _imagen.Width;

    // ───────────── Geometría ─────────────

    private Size TamanoDibujo()
    {
        if (_imagen == null) return Size.Empty;
        // Se usa el tamaño sin barras de desplazamiento, para que no "salte" al aparecer.
        int anchoDisp = Math.Max(50, Width - Margen * 2 - SystemInformation.VerticalScrollBarWidth);
        int altoDisp = Math.Max(50, Height - Margen * 2);
        double escala = _ajustarAncho
            ? (double)anchoDisp / _imagen.Width
            : Math.Min((double)anchoDisp / _imagen.Width, (double)altoDisp / _imagen.Height);
        escala *= _zoom;
        return new Size(Math.Max(1, (int)(_imagen.Width * escala)), Math.Max(1, (int)(_imagen.Height * escala)));
    }

    /// <summary>Dónde está la página en pantalla (coordenadas del control).</summary>
    private Rectangle RectPagina()
    {
        var t = TamanoDibujo();
        if (t.IsEmpty) return Rectangle.Empty;
        int x = Math.Max(Margen, (ClientSize.Width - t.Width) / 2) + AutoScrollPosition.X;
        int y = Math.Max(Margen, (ClientSize.Height - t.Height) / 2) + AutoScrollPosition.Y;
        return new Rectangle(x, y, t.Width, t.Height);
    }

    /// <summary>Página de referencia para medir texto (tamaño de la imagen de vista).</summary>
    private RectangleF PaginaRef() => _imagen == null ? new RectangleF(0, 0, 1000, 1294) : new RectangleF(0, 0, _imagen.Width, _imagen.Height);

    private PointF AProporcion(Point p)
    {
        var r = RectPagina();
        return r.Width == 0 ? PointF.Empty : new PointF((p.X - r.X) / (float)r.Width, (p.Y - r.Y) / (float)r.Height);
    }

    private void Recalcular()
    {
        var t = TamanoDibujo();
        AutoScrollMinSize = t.IsEmpty ? Size.Empty : new Size(t.Width + Margen * 2, t.Height + Margen * 2);
    }

    private RectangleF[] Asas(RectangleF r) => new[]
    {
        new RectangleF(r.Left, r.Top, 0, 0), new RectangleF(r.Left + r.Width / 2, r.Top, 0, 0), new RectangleF(r.Right, r.Top, 0, 0),
        new RectangleF(r.Right, r.Top + r.Height / 2, 0, 0), new RectangleF(r.Right, r.Bottom, 0, 0),
        new RectangleF(r.Left + r.Width / 2, r.Bottom, 0, 0), new RectangleF(r.Left, r.Bottom, 0, 0), new RectangleF(r.Left, r.Top + r.Height / 2, 0, 0),
    }.Select(a => new RectangleF(a.X - TamAsa / 2f, a.Y - TamAsa / 2f, TamAsa, TamAsa)).ToArray();

    private Anotacion? ElementoEn(Point p)
    {
        if (_capa == null) return null;
        var pag = RectPagina();
        for (int i = _capa.Items.Count - 1; i >= 0; i--)
        {
            var r = _capa.Items[i].EnPixeles(pag);
            r.Inflate(4, 4);
            if (r.Contains(p)) return _capa.Items[i];
        }
        return null;
    }

    // ───────────── Pintado ─────────────

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        TerminarTexto();
        Recalcular();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (_imagen == null)
        {
            if (_aviso != null)
                TextRenderer.DrawText(g, _aviso, Font, ClientRectangle, Color.Gainsboro,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            DibujarEfecto(g);
            return;
        }
        var t = TamanoDibujo();
        var pag = RectPagina();
        bool directo = t.Width > _imagen.Width; // más grande que la imagen: no vale la pena (ni hay memoria) para una copia
        if (directo)
        {
            _escalada?.Dispose(); _escalada = null;
        }
        else if (_escalada == null || _tamEscalada != t)
        {
            // Se escala una sola vez con buena calidad; después pintar es solo copiar píxeles.
            _escalada?.Dispose();
            // Premultiplicado: GDI+ lo copia a pantalla varias veces más rápido (importa en las animaciones).
            _escalada = new Bitmap(t.Width, t.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var gg = Graphics.FromImage(_escalada))
            {
                gg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                gg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                gg.DrawImage(_imagen, 0, 0, t.Width, t.Height);
            }
            _tamEscalada = t;
        }
        using (var sombra = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
            g.FillRectangle(sombra, pag.X + 4, pag.Y + 4, pag.Width, pag.Height);
        if (directo)
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(_imagen, pag);
        }
        else g.DrawImageUnscaled(_escalada!, pag.X, pag.Y);

        // Elementos agregados.
        if (_capa != null)
        {
            var estado = g.Save();
            g.SetClip(pag);
            foreach (var a in _capa.Items)
            {
                if (ReferenceEquals(a, _textoEditado)) continue;
                if (ReferenceEquals(a, _editadoActual)) { _editadoActual.DibujarBorrado(g, pag); continue; }
                a.Dibujar(g, pag, final: false);
            }
            DibujarCapaTexto(g, pag);
            g.Restore(estado);
        }

        // Lo que se está dibujando ahora.
        if (_arrastre == Arrastre.Crear && _nueva.Width > 0)
        {
            var r = new RectangleF(pag.X + _nueva.X * pag.Width, pag.Y + _nueva.Y * pag.Height, _nueva.Width * pag.Width, _nueva.Height * pag.Height);
            using var b = new SolidBrush(_herramienta switch
            {
                Herramienta.Resaltar => Color.FromArgb(110, 255, 235, 59),
                Herramienta.Corrector => Color.White,
                _ => Color.Transparent,
            });
            g.FillRectangle(b, r);
            using var p = new Pen(_herramienta == Herramienta.Rectangulo ? ColorActual : Color.FromArgb(150, 60, 60, 60),
                _herramienta == Herramienta.Rectangulo ? Math.Max(1f, GrosorActual * pag.Width) : 1f);
            g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
        }
        if (_arrastre == Arrastre.Trazo && _trazo.Count > 1)
        {
            using var p = new Pen(ColorActual, Math.Max(1f, GrosorActual * pag.Width)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawLines(p, _trazo.Select(q => new PointF(pag.X + q.X * pag.Width, pag.Y + q.Y * pag.Height)).ToArray());
        }

        // Selección: marco punteado y asas.
        if (_sel != null && _capa?.Items.Contains(_sel) == true && !ReferenceEquals(_sel, _textoEditado))
        {
            var r = _sel.EnPixeles(pag);
            using var marco = new Pen(Color.FromArgb(37, 99, 235), 1.5f) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(marco, r.X, r.Y, r.Width, r.Height);
            using var relleno = new SolidBrush(Color.White);
            using var borde = new Pen(Color.FromArgb(37, 99, 235), 1.5f);
            foreach (var a in Asas(r)) { g.FillRectangle(relleno, a); g.DrawRectangle(borde, a.X, a.Y, a.Width, a.Height); }
        }

        DibujarEfecto(g);

        if (_rotulo.Length > 0)
        {
            var tam = TextRenderer.MeasureText(_rotulo, Font);
            var r = new Rectangle((ClientSize.Width - tam.Width) / 2 - 10, ClientSize.Height - tam.Height - 18, tam.Width + 20, tam.Height + 8);
            using var fondo = new SolidBrush(Color.FromArgb(170, 30, 30, 30));
            g.FillRectangle(fondo, r);
            TextRenderer.DrawText(g, _rotulo, Font, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    // ───────────── Ratón ─────────────

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        TerminarTexto();
        if (_imagen == null || _capa == null) return;
        var prop = AProporcion(e.Location);
        _inicio = prop;
        _inicioPantalla = e.Location;
        _scrollInicio = new Point(-AutoScrollPosition.X, -AutoScrollPosition.Y);

        if (_herramienta == Herramienta.SeleccionarTexto) { RatonAbajoSeleccion(e); return; }
        if (_herramienta == Herramienta.EditarTexto && e.Button == MouseButtons.Left) { RatonAbajoEditar(e); return; }

        if (e.Button == MouseButtons.Right)
        {
            var el = ElementoEn(e.Location);
            if (el != null) { _sel = el; Invalidate(); SeleccionCambiada?.Invoke(); MenuElemento?.Invoke(el, e.Location); }
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        switch (_herramienta)
        {
            case Herramienta.Seleccionar:
                if (_sel != null)
                {
                    var asas = Asas(_sel.EnPixeles(RectPagina()));
                    for (int i = 0; i < asas.Length; i++)
                    {
                        var a = asas[i]; a.Inflate(3, 3);
                        if (a.Contains(e.Location)) { _antesDeArrastrar = _capa.Copia(); _arrastre = Arrastre.Asa; _asa = i; _cajaInicio = _sel.Caja; return; }
                    }
                }
                var el = ElementoEn(e.Location);
                if (!ReferenceEquals(el, _sel)) { _sel = el; SeleccionCambiada?.Invoke(); }
                if (el != null) { _antesDeArrastrar = _capa.Copia(); _arrastre = Arrastre.Mover; _cajaInicio = el.Caja; Cursor = Cursors.SizeAll; }
                else { _arrastre = Arrastre.Desplazar; Cursor = Cursors.Hand; }
                Invalidate();
                break;
            case Herramienta.Texto when e.Clicks == 1:
                {
                    var t = new AnotTexto { Color = ColorActual, TamFuente = TamTextoActual, Caja = new RectangleF(prop.X, prop.Y, 0.05f, 0.02f) };
                    EditarTexto(t, nuevo: true);
                    break;
                }
            case Herramienta.Lapiz:
                _arrastre = Arrastre.Trazo;
                _trazo.Clear(); _trazo.Add(prop);
                break;
            case Herramienta.Texto:
                break;
            default:
                _arrastre = Arrastre.Crear;
                _nueva = new RectangleF(prop, SizeF.Empty);
                break;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_imagen == null) return;
        var prop = AProporcion(e.Location);
        float dx = prop.X - _inicio.X, dy = prop.Y - _inicio.Y;
        switch (_arrastre)
        {
            case Arrastre.Desplazar:
                AutoScrollPosition = new Point(_scrollInicio.X - (e.X - _inicioPantalla.X), _scrollInicio.Y - (e.Y - _inicioPantalla.Y));
                Invalidate();
                return;
            case Arrastre.Mover when _sel != null:
                _sel.Caja = DentroDeLaPagina(new RectangleF(_cajaInicio.X + dx, _cajaInicio.Y + dy, _cajaInicio.Width, _cajaInicio.Height));
                Invalidate();
                return;
            case Arrastre.Asa when _sel != null:
                _sel.Caja = Estirar(_cajaInicio, _asa, dx, dy, _sel.MantenerProporcion && _asa % 2 == 0 && !ModifierKeys.HasFlag(Keys.Shift));
                Invalidate();
                return;
            case Arrastre.Crear:
                _nueva = RectangleF.FromLTRB(Math.Min(_inicio.X, prop.X), Math.Min(_inicio.Y, prop.Y), Math.Max(_inicio.X, prop.X), Math.Max(_inicio.Y, prop.Y));
                _nueva.Intersect(new RectangleF(0, 0, 1, 1));
                Invalidate();
                return;
            case Arrastre.Trazo:
                _trazo.Add(prop);
                Invalidate();
                return;
            case Arrastre.SeleccionTexto:
                {
                    var t = TextoActual;
                    if (t == null || _ancla < 0) return;
                    int i = PalabraEn(e.Location, exacta: false);
                    bool seMovio = Math.Abs(e.X - _inicioSeleccion.X) > 3 || Math.Abs(e.Y - _inicioSeleccion.Y) > 3;
                    if (i >= 0 && (seMovio || i != _ancla)) SeleccionarPalabras(t, _ancla, i);
                    return;
                }
        }
        if (_herramienta == Herramienta.SeleccionarTexto)
        {
            Cursor = TextoActual != null && PalabraEn(e.Location, exacta: true) >= 0 ? Cursors.IBeam : Cursors.Default;
            return;
        }
        if (_herramienta == Herramienta.EditarTexto)
        {
            var ed = _editorTexto == null ? ReemplazoEn(e.Location) : null;
            int li = ed == null && _editorTexto == null ? LineaEn(e.Location) : -1;
            if (!ReferenceEquals(ed, _editadoBajo) || li != _lineaBajo) { _editadoBajo = ed; _lineaBajo = li; Invalidate(); }
            Cursor = ed != null || li >= 0 ? Cursors.IBeam : Cursors.Default;
            return;
        }
        // Sin arrastrar: el cursor indica qué se puede hacer.
        if (_herramienta == Herramienta.Seleccionar)
        {
            Cursor c = Cursors.Default;
            if (_sel != null)
            {
                var asas = Asas(_sel.EnPixeles(RectPagina()));
                for (int i = 0; i < asas.Length; i++)
                {
                    var a = asas[i]; a.Inflate(3, 3);
                    if (a.Contains(e.Location)) { c = i is 0 or 4 ? Cursors.SizeNWSE : i is 2 or 6 ? Cursors.SizeNESW : i is 1 or 5 ? Cursors.SizeNS : Cursors.SizeWE; break; }
                }
            }
            if (c == Cursors.Default && ElementoEn(e.Location) != null) c = Cursors.SizeAll;
            Cursor = c;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        TerminarArrastre();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_lineaBajo >= 0 || _editadoBajo != null) { _lineaBajo = -1; _editadoBajo = null; Invalidate(); }
    }

    // Si se pierde el ratón a mitad de un arrastre (Alt+Tab, un diálogo…), se cierra igual que al soltar.
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (_arrastre != Arrastre.Ninguno && !Capture) TerminarArrastre();
    }

    private static RectangleF DentroDeLaPagina(RectangleF c)
    {
        // Que al menos un trocito siga sobre la página (si no, se perdería al guardar).
        const float borde = 0.03f;
        c.X = Math.Clamp(c.X, borde - c.Width, 1 - borde);
        c.Y = Math.Clamp(c.Y, borde - c.Height, 1 - borde);
        return c;
    }

    private void TerminarArrastre()
    {
        var fue = _arrastre;
        _arrastre = Arrastre.Ninguno;
        switch (fue)
        {
            case Arrastre.Mover or Arrastre.Asa:
                Cursor = Cursors.Default;
                if (_sel != null && _sel.Caja != _cajaInicio && _capa != null && _antesDeArrastrar != null)
                {
                    if (fue == Arrastre.Asa && _sel is AnotTexto tx)
                    {
                        // El texto estirado crece de letra (y la caja se ajusta a la nueva letra).
                        float esc = _asa is 3 or 7 ? _sel.Caja.Width / Math.Max(1e-4f, _cajaInicio.Width) : _sel.Caja.Height / Math.Max(1e-4f, _cajaInicio.Height);
                        tx.TamFuente = Math.Clamp(tx.TamFuente * esc, 0.004f, 0.2f);
                        tx.AjustarCaja(PaginaRef());
                    }
                    _capa.Guardar(_antesDeArrastrar);
                    Editado?.Invoke();
                }
                _antesDeArrastrar = null;
                Invalidate();
                break;
            case Arrastre.Desplazar:
                Cursor = Cursors.Default;
                break;
            case Arrastre.Crear when _capa != null:
                var pag = RectPagina();
                if (_nueva.Width * pag.Width >= 4 && _nueva.Height * pag.Height >= 4)
                {
                    Anotacion a = _herramienta switch
                    {
                        Herramienta.Resaltar => new AnotResaltado(),
                        Herramienta.Corrector => new AnotCorrector(),
                        _ => new AnotRectangulo { Color = ColorActual, Grosor = GrosorActual },
                    };
                    a.Caja = _nueva;
                    _capa.Recordar();
                    _capa.Items.Add(a);
                    Editado?.Invoke();
                }
                _nueva = RectangleF.Empty;
                Invalidate();
                break;
            case Arrastre.Trazo when _capa != null:
                if (_trazo.Count > 1)
                {
                    var t = new AnotTrazo { Color = ColorActual, Grosor = GrosorActual };
                    t.Fijar(_trazo.ToList());
                    _capa.Recordar();
                    _capa.Items.Add(t);
                    Editado?.Invoke();
                }
                _trazo.Clear();
                Invalidate();
                break;
        }
    }

    private static RectangleF Estirar(RectangleF c, int asa, float dx, float dy, bool proporcion)
    {
        float l = c.Left, t = c.Top, r = c.Right, b = c.Bottom;
        if (asa is 0 or 6 or 7) l += dx;
        if (asa is 2 or 3 or 4) r += dx;
        if (asa is 0 or 1 or 2) t += dy;
        if (asa is 4 or 5 or 6) b += dy;
        const float min = 0.01f;
        if (r - l < min) { if (asa is 0 or 6 or 7) l = r - min; else r = l + min; }
        if (b - t < min) { if (asa is 0 or 1 or 2) t = b - min; else b = t + min; }
        if (proporcion && c.Width > 0 && c.Height > 0)
        {
            // Esquinas: se conserva la forma tomando el mayor de los dos cambios.
            float esc = Math.Max((r - l) / c.Width, (b - t) / c.Height);
            float w = c.Width * esc, h = c.Height * esc;
            if (asa is 0 or 6) l = r - w; else r = l + w;
            if (asa is 0 or 2) t = b - h; else b = t + h;
        }
        return RectangleF.FromLTRB(l, t, r, b);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (ModifierKeys.HasFlag(Keys.Control))
        {
            TerminarTexto();
            _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.15f : 1 / 1.15f), 0.3f, 6f);
            Recalcular();
            Invalidate();
            return;
        }
        // Al llegar al borde y seguir girando la rueda, se pasa de página (como en PaperPort).
        int antes = -AutoScrollPosition.Y;
        base.OnMouseWheel(e);
        if (-AutoScrollPosition.Y == antes)
        {
            if (++_toquesBorde >= 2) { _toquesBorde = 0; CambiarPagina?.Invoke(e.Delta > 0 ? -1 : 1); }
        }
        else _toquesBorde = 0;
        Invalidate();
    }

    protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); TerminarTexto(); Invalidate(); }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (_herramienta == Herramienta.Seleccionar && ElementoEn(e.Location) is AnotTexto t) { EditarTexto(t, nuevo: false); return; }
        if (_herramienta == Herramienta.Seleccionar && ElementoEn(e.Location) is AnotTextoEditado te) { EditarLinea(null, te); return; }
        if (_herramienta != Herramienta.Seleccionar || ElementoEn(e.Location) != null) return;
        _ajustarAncho = !_ajustarAncho;
        _zoom = 1f;
        Recalcular();
        Invalidate();
    }

    // ───────────── Texto ─────────────

    private void EditarTexto(AnotTexto t, bool nuevo)
    {
        TerminarTexto();
        if (_capa == null) return;
        _capa.Recordar();
        if (nuevo) _capa.Items.Add(t);
        _textoEditado = t;
        _sel = t;
        var pag = RectPagina();
        var r = t.EnPixeles(pag);
        float tamPx = Math.Max(8f, t.TamFuente * pag.Height);
        _editorTexto = new TextBox
        {
            Multiline = true, BorderStyle = BorderStyle.FixedSingle, Text = t.Texto,
            Font = new Font("Arial", tamPx, t.Negrita ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel),
            ForeColor = t.Color, BackColor = Color.FromArgb(255, 255, 240),
            Location = new Point((int)r.X, (int)r.Y),
            Width = Math.Max((int)r.Width + 40, 220), Height = Math.Max((int)r.Height + 12, (int)(tamPx * 1.6f) + 8),
        };
        _editorTexto.TextChanged += (_, _) =>
        {
            if (_editorTexto == null) return;
            var lineas = Math.Max(1, _editorTexto.Lines.Length);
            _editorTexto.Height = (int)(tamPx * 1.25f * lineas + tamPx * 0.6f) + 8;
        };
        _editorTexto.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape || (e.KeyCode == Keys.Enter && e.Control)) { e.SuppressKeyPress = true; TerminarTexto(); Focus(); }
        };
        var esta = _editorTexto;
        _editorTexto.LostFocus += (_, _) =>
        {
            if (IsHandleCreated && !IsDisposed)
                BeginInvoke(() => { if (ReferenceEquals(_editorTexto, esta)) TerminarTexto(); });
        };
        Controls.Add(_editorTexto);
        _editorTexto.Focus();
        _editorTexto.SelectAll();
        Invalidate();
    }

    /// <summary>Confirma el texto que se está escribiendo (si lo hay).</summary>
    public void TerminarTexto()
    {
        if (_editorTexto != null && (_lineaEditada != null || _editadoActual != null)) { TerminarLinea(confirmar: true); return; }
        var caja = _editorTexto;
        var t = _textoEditado;
        if (caja == null || t == null) return;
        _editorTexto = null;
        _textoEditado = null;
        t.Texto = caja.Text.TrimEnd();
        Controls.Remove(caja);
        caja.Dispose();
        if (t.Texto.Length == 0) { _capa?.Items.Remove(t); if (ReferenceEquals(_sel, t)) _sel = null; }
        else t.AjustarCaja(PaginaRef());
        if (_herramienta == Herramienta.Texto) Herramienta = Herramienta.Seleccionar;
        Invalidate();
        Editado?.Invoke();
        SeleccionCambiada?.Invoke();
    }

    // ───────────── Teclado ─────────────

    protected override bool IsInputKey(Keys k) =>
        k is Keys.PageDown or Keys.PageUp or Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Home or Keys.End || base.IsInputKey(k);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_sel != null && _capa != null && e.KeyCode is Keys.Up or Keys.Down or Keys.Left or Keys.Right)
        {
            float paso = e.Shift ? 0.01f : 0.002f;
            if (!_empujando) { _capa.Recordar(); _empujando = true; }
            _sel.Caja.Offset(e.KeyCode == Keys.Left ? -paso : e.KeyCode == Keys.Right ? paso : 0, e.KeyCode == Keys.Up ? -paso : e.KeyCode == Keys.Down ? paso : 0);
            _sel.Caja = DentroDeLaPagina(_sel.Caja);
            Invalidate(); Editado?.Invoke(); e.Handled = true;
            return;
        }
        switch (e.KeyCode)
        {
            case Keys.Delete when _sel != null: BorrarSeleccion(); e.Handled = true; break;
            case Keys.Escape when _herramienta == Herramienta.SeleccionarTexto && HayTextoSeleccionado: LimpiarSeleccionTexto(); break;
            case Keys.Escape: _sel = null; Herramienta = Herramienta.Seleccionar; break;
            case Keys.PageDown: CambiarPagina?.Invoke(1); e.Handled = true; break;
            case Keys.PageUp: CambiarPagina?.Invoke(-1); e.Handled = true; break;
            case Keys.Down: AutoScrollPosition = new Point(-AutoScrollPosition.X, -AutoScrollPosition.Y + 60); Invalidate(); break;
            case Keys.Up: AutoScrollPosition = new Point(-AutoScrollPosition.X, Math.Max(0, -AutoScrollPosition.Y - 60)); Invalidate(); break;
            case Keys.Add or Keys.Oemplus when e.Control: _zoom = Math.Min(6f, _zoom * 1.15f); Recalcular(); Invalidate(); break;
            case Keys.Subtract or Keys.OemMinus when e.Control: _zoom = Math.Max(0.3f, _zoom / 1.15f); Recalcular(); Invalidate(); break;
            case Keys.D0 or Keys.NumPad0 when e.Control: _zoom = 1f; Recalcular(); Invalidate(); break;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); _empujando = false; }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_herramienta == Herramienta.SeleccionarTexto && _editorTexto == null)
        {
            if (keyData is (Keys.Control | Keys.C) or (Keys.Control | Keys.Insert)) { CopiarTexto(); return true; }
            if (keyData == (Keys.Control | Keys.A)) { SeleccionarTodoElTexto(); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DetenerEfecto();
            _escalada?.Dispose();
            _menuTexto?.Dispose();
            _fuenteEtiqueta?.Dispose();
        }
        base.Dispose(disposing);
    }

    // ───────────── Texto reconocido: seleccionar y copiar ─────────────

    private TextoPagina? TextoActual => _imagen == null ? null : _capa?.Texto;

    private static RectangleF EnPantalla(RectangleF n, Rectangle pag) =>
        new(pag.X + n.X * pag.Width, pag.Y + n.Y * pag.Height, n.Width * pag.Width, n.Height * pag.Height);

    /// <summary>Hay palabras seleccionadas (herramienta «Seleccionar texto»).</summary>
    public bool HayTextoSeleccionado => _selIni >= 0 && _textoSel != null && ReferenceEquals(_textoSel, _capa?.Texto);

    /// <summary>El texto seleccionado: palabras separadas por espacios y líneas por saltos de línea.</summary>
    public string TextoSeleccionado => HayTextoSeleccionado ? _textoSel!.Extraer(_selIni, _selFin) : "";

    public void SeleccionarTodoElTexto()
    {
        var t = TextoActual;
        if (t == null || t.Palabras.Count == 0) return;
        _ancla = 0;
        SeleccionarPalabras(t, 0, t.Palabras.Count - 1);
    }

    /// <summary>Copia el texto seleccionado al portapapeles. Devuelve false si no había nada o falló.</summary>
    public bool CopiarTexto()
    {
        var s = TextoSeleccionado;
        if (s.Length == 0) return false;
        try { Clipboard.SetText(s); return true; }
        catch (Exception ex) when (ex is ExternalException or ThreadStateException) { return false; }
    }

    private void SeleccionarPalabras(TextoPagina t, int a, int b)
    {
        _textoSel = t;
        _selIni = Math.Min(a, b); _selFin = Math.Max(a, b);
        Invalidate();
    }

    private void LimpiarSeleccionTexto()
    {
        if (_selIni < 0 && _textoSel == null) return;
        _selIni = _selFin = _ancla = -1;
        _textoSel = null;
        Invalidate();
    }

    /// <summary>
    /// Palabra en un punto de la pantalla. exacta: solo si el punto está sobre ella; si no, la más cercana
    /// (primero la línea más cercana en vertical, luego la palabra más cercana en horizontal).
    /// </summary>
    private int PalabraEn(Point p, bool exacta)
    {
        var t = TextoActual;
        if (t == null || t.Palabras.Count == 0) return -1;
        var pag = RectPagina();
        if (pag.Width == 0) return -1;
        if (exacta)
        {
            foreach (var w in t.Palabras)
            {
                var r = EnPantalla(w.Caja, pag); r.Inflate(3, 3);
                if (r.Contains(p)) return w.Indice;
            }
            return -1;
        }
        int mejorLinea = -1; float mejorD = float.MaxValue;
        for (int i = 0; i < t.Lineas.Count; i++)
        {
            if (t.Lineas[i].Palabras.Count == 0) continue;
            var r = EnPantalla(t.Lineas[i].Caja, pag);
            float dy = p.Y < r.Top ? r.Top - p.Y : p.Y > r.Bottom ? p.Y - r.Bottom : 0;
            float dx = p.X < r.Left ? r.Left - p.X : p.X > r.Right ? p.X - r.Right : 0;
            float d = dy * 4 + dx * 0.5f;
            if (d < mejorD) { mejorD = d; mejorLinea = i; }
        }
        if (mejorLinea < 0) return -1;
        PalabraOcr? mejor = null; float md = float.MaxValue;
        foreach (var w in t.Lineas[mejorLinea].Palabras)
        {
            var r = EnPantalla(w.Caja, pag);
            float d = p.X < r.Left ? r.Left - p.X : p.X > r.Right ? p.X - r.Right : 0;
            if (d < md) { md = d; mejor = w; }
        }
        return mejor?.Indice ?? -1;
    }

    private void RatonAbajoSeleccion(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right) { MostrarMenuTexto(e.Location); return; }
        var t = TextoActual;
        if (e.Button != MouseButtons.Left || t == null || t.Palabras.Count == 0) return;
        long ahora = Environment.TickCount64;
        if (e.Clicks >= 2)
        {
            // Doble clic: la palabra.
            int i = PalabraEn(e.Location, exacta: true);
            if (i < 0) i = PalabraEn(e.Location, exacta: false);
            if (i >= 0) { _ancla = i; SeleccionarPalabras(t, i, i); }
            _ultimoDobleClic = ahora; _puntoDobleClic = e.Location;
            return;
        }
        var tam = SystemInformation.DoubleClickSize;
        if (ahora - _ultimoDobleClic <= SystemInformation.DoubleClickTime
            && Math.Abs(e.X - _puntoDobleClic.X) <= tam.Width && Math.Abs(e.Y - _puntoDobleClic.Y) <= tam.Height)
        {
            // Triple clic: la línea.
            _ultimoDobleClic = 0;
            int i = PalabraEn(e.Location, exacta: false);
            if (i < 0) return;
            var linea = t.Lineas[t.Palabras[i].Linea];
            _ancla = linea.Palabras[0].Indice;
            SeleccionarPalabras(t, linea.Palabras[0].Indice, linea.Palabras[^1].Indice);
            return;
        }
        int aqui = PalabraEn(e.Location, exacta: false);
        if (ModifierKeys.HasFlag(Keys.Shift) && HayTextoSeleccionado && _ancla >= 0 && aqui >= 0)
            SeleccionarPalabras(t, _ancla, aqui);      // Mayús+clic: extiende desde el ancla
        else
        {
            _ancla = aqui;
            _selIni = _selFin = -1;
            _textoSel = t;
            Invalidate();
        }
        _inicioSeleccion = e.Location;
        _arrastre = Arrastre.SeleccionTexto;
    }

    private void MostrarMenuTexto(Point p)
    {
        if (_menuTexto == null)
        {
            _menuTexto = new ContextMenuStrip();
            var copiar = new ToolStripMenuItem("Copiar", null, (_, _) => CopiarTexto()) { ShortcutKeyDisplayString = "Ctrl+C" };
            var todo = new ToolStripMenuItem("Seleccionar todo", null, (_, _) => SeleccionarTodoElTexto()) { ShortcutKeyDisplayString = "Ctrl+A" };
            _menuTexto.Items.AddRange(new ToolStripItem[] { copiar, todo });
            _menuTexto.Opening += (_, _) =>
            {
                copiar.Enabled = HayTextoSeleccionado;
                todo.Enabled = TextoActual?.Palabras.Count > 0;
            };
        }
        _menuTexto.Show(this, p);
    }

    // ───────────── Texto reconocido: editar líneas ─────────────

    /// <summary>Línea reconocida bajo el punto (−1 si ninguna). Si se solapan, gana la más pequeña.</summary>
    private int LineaEn(Point p)
    {
        var t = TextoActual;
        if (t == null) return -1;
        var pag = RectPagina();
        int mejor = -1; float area = float.MaxValue;
        for (int i = 0; i < t.Lineas.Count; i++)
        {
            var r = EnPantalla(t.Lineas[i].Caja, pag); r.Inflate(3, 3);
            if (!r.Contains(p) || Reemplazada(t.Lineas[i])) continue;
            if (r.Width * r.Height < area) { area = r.Width * r.Height; mejor = i; }
        }
        return mejor;
    }

    private bool Reemplazada(LineaOcr l) =>
        _capa != null && _capa.Items.Any(a => a is AnotTextoEditado te && te.CajaOriginal == l.Caja);

    private AnotTextoEditado? ReemplazoEn(Point p)
    {
        if (_capa == null) return null;
        var pag = RectPagina();
        for (int i = _capa.Items.Count - 1; i >= 0; i--)
            if (_capa.Items[i] is AnotTextoEditado te)
            {
                var r = te.EnPixeles(pag); r.Inflate(3, 3);
                if (r.Contains(p)) return te;
            }
        return null;
    }

    private void RatonAbajoEditar(MouseEventArgs e)
    {
        var ed = ReemplazoEn(e.Location);
        if (ed != null) { EditarLinea(null, ed); return; }
        var t = TextoActual;
        if (t == null) return;
        int li = LineaEn(e.Location);
        if (li >= 0) EditarLinea(t.Lineas[li], null);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// Abre el editor sobre una línea reconocida (linea) o sobre un reemplazo ya hecho (existente), con
    /// la misma letra, tamaño, color y fondo, para que lo escrito se vea como el original.
    /// </summary>
    private void EditarLinea(LineaOcr? linea, AnotTextoEditado? existente)
    {
        TerminarTexto();
        if (_capa == null || (linea == null && existente == null)) return;
        var pag = RectPagina();
        string familia, texto; bool negrita; Color color, fondo; PointF origen; float em; RectangleF zona;
        if (existente != null)
        {
            familia = existente.Fuente; negrita = existente.Negrita; color = existente.Color; fondo = existente.ColorFondo;
            texto = existente.Texto;
            origen = existente.OrigenEnPixeles(pag, out em);
            zona = existente.BorradoEnPixeles(pag);
        }
        else
        {
            var l = linea!;
            familia = l.Fuente; negrita = l.Negrita; color = l.ColorTexto; fondo = l.ColorFondo;
            texto = l.Texto;
            origen = new PointF(pag.X + l.InicioX * pag.Width, pag.Y + l.LineaBase * pag.Height);
            em = l.TamFuente * pag.Height;
            zona = EnPantalla(l.Caja, pag);
        }
        _sel = null;
        _lineaEditada = linea;
        _editadoActual = existente;
        _lineaBajo = -1; _editadoBajo = null;

        float emEd = Math.Max(9f, em);
        var fuente = new Font(familia, emEd, negrita ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        float unidades = fuente.FontFamily.GetEmHeight(fuente.Style);
        float asc = fuente.FontFamily.GetCellAscent(fuente.Style) / unidades * emEd;
        var caja = new TextBox
        {
            Multiline = false, BorderStyle = BorderStyle.None, Text = texto, Font = fuente,
            ForeColor = color, BackColor = Color.FromArgb(255, fondo),
        };
        int ancho = Math.Max((int)(zona.Right - origen.X + emEd), TextRenderer.MeasureText(texto + "  ", fuente).Width);
        caja.SetBounds((int)Math.Round(origen.X), (int)Math.Round(origen.Y - asc), Math.Max(60, ancho), caja.PreferredHeight);
        caja.TextChanged += (_, _) =>
        {
            int w = TextRenderer.MeasureText(caja.Text + "  ", caja.Font).Width;
            if (w > caja.Width) caja.Width = w;
        };
        caja.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; TerminarLinea(confirmar: false); Focus(); }
            else if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; TerminarLinea(confirmar: true); Focus(); }
        };
        caja.LostFocus += (_, _) =>
        {
            if (IsHandleCreated && !IsDisposed)
                BeginInvoke(() => { if (ReferenceEquals(_editorTexto, caja)) TerminarLinea(confirmar: true); });
        };
        _editorTexto = caja;
        Controls.Add(caja);
        // Sin márgenes internos: así el texto queda justo donde estaba el original.
        if (caja.IsHandleCreated) SendMessage(caja.Handle, 0xD3 /* EM_SETMARGINS */, (IntPtr)3, IntPtr.Zero);
        caja.Focus();
        caja.SelectAll();
        Invalidate();
    }

    /// <summary>Cierra el editor de línea: confirmar crea/actualiza el reemplazo (si el texto cambió).</summary>
    private void TerminarLinea(bool confirmar)
    {
        var caja = _editorTexto;
        if (caja == null) return;
        var linea = _lineaEditada; var ed = _editadoActual;
        _editorTexto = null; _lineaEditada = null; _editadoActual = null;
        string nuevo = caja.Text.Trim();
        Controls.Remove(caja);
        var fuente = caja.Font;
        caja.Dispose();
        fuente.Dispose();
        if (confirmar && _capa != null)
        {
            if (ed != null)
            {
                if (nuevo != ed.Texto && _capa.Items.Contains(ed))
                {
                    _capa.Recordar();
                    ed.Texto = nuevo;
                    ed.Ajustar();
                    Editado?.Invoke();
                }
            }
            else if (linea != null && _capa.Texto != null && nuevo != linea.Texto)
            {
                var a = AnotTextoEditado.DesdeLinea(linea, _capa.Texto, nuevo);
                _capa.Recordar();
                _capa.Items.Add(a);
                Editado?.Invoke();
            }
        }
        Invalidate();
        SeleccionCambiada?.Invoke();
    }

    private void DibujarCapaTexto(Graphics g, Rectangle pag)
    {
        var t = TextoActual;
        if (t == null) return;
        if (_herramienta == Herramienta.SeleccionarTexto && HayTextoSeleccionado)
        {
            using var b = new SolidBrush(Color.FromArgb(95, 51, 136, 255));
            var pal = t.Palabras;
            int i = Math.Max(0, _selIni), fin = Math.Min(_selFin, pal.Count - 1);
            while (i <= fin)
            {
                int linea = pal[i].Linea, j = i;
                var r = EnPantalla(pal[i].Caja, pag);
                while (j + 1 <= fin && pal[j + 1].Linea == linea) { j++; r = RectangleF.Union(r, EnPantalla(pal[j].Caja, pag)); }
                var lr = EnPantalla(t.Lineas[linea].Caja, pag);
                g.FillRectangle(b, RectangleF.FromLTRB(r.Left - 1, lr.Top - 1, r.Right + 1, lr.Bottom + 1));
                i = j + 1;
            }
        }
        if (_herramienta == Herramienta.EditarTexto && _editorTexto == null)
        {
            var hechas = _capa!.Items.OfType<AnotTextoEditado>().Select(a => a.CajaOriginal).ToHashSet();
            using var punteado = new Pen(Color.FromArgb(140, 37, 99, 235), 1f) { DashStyle = DashStyle.Dash };
            using var firme = new Pen(Color.FromArgb(37, 99, 235), 1.5f);
            using var relleno = new SolidBrush(Color.FromArgb(38, 37, 99, 235));
            for (int i = 0; i < t.Lineas.Count; i++)
            {
                if (hechas.Contains(t.Lineas[i].Caja)) continue;
                var r = EnPantalla(t.Lineas[i].Caja, pag); r.Inflate(2, 2);
                if (i == _lineaBajo) { g.FillRectangle(relleno, r); g.DrawRectangle(firme, r.X, r.Y, r.Width, r.Height); }
                else g.DrawRectangle(punteado, r.X, r.Y, r.Width, r.Height);
            }
            if (_editadoBajo != null && _capa.Items.Contains(_editadoBajo))
            {
                var r = _editadoBajo.EnPixeles(pag); r.Inflate(2, 2);
                g.FillRectangle(relleno, r); g.DrawRectangle(firme, r.X, r.Y, r.Width, r.Height);
            }
        }
    }

    // ───────────── Efectos (escaneo / reconocimiento) ─────────────

    private const double PeriodoEscaneo = 2.4, PeriodoOcr = 2.2;
    private Font? _fuenteEtiqueta;

    public EfectoVisor Efecto => _efecto;

    /// <summary>Empieza una animación sobre la página (o sobre el visor vacío). No bloquea la edición.</summary>
    public void IniciarEfecto(EfectoVisor efecto)
    {
        if (efecto == EfectoVisor.Ninguno) { DetenerEfecto(); return; }
        if (IsDisposed) return;
        _efecto = efecto;
        _cicloEfecto = -1;
        _zonaEfectoAnterior = Rectangle.Empty;
        _relojEfecto.Restart();
        if (_timerEfecto == null)
        {
            _timerEfecto = new System.Windows.Forms.Timer { Interval = 16 };
            _timerEfecto.Tick += TickEfecto;
        }
        _timerEfecto.Start();
        Invalidate(ZonaEfecto());
    }

    /// <summary>Detiene la animación (se puede llamar aunque no haya ninguna).</summary>
    public void DetenerEfecto()
    {
        if (_timerEfecto != null)
        {
            _timerEfecto.Stop();
            _timerEfecto.Tick -= TickEfecto;
            _timerEfecto.Dispose();
            _timerEfecto = null;
        }
        _relojEfecto.Reset();
        if (_efecto == EfectoVisor.Ninguno) return;
        _efecto = EfectoVisor.Ninguno;
        if (!IsDisposed) Invalidate(ZonaEfecto());
    }

    private double TiempoEfecto => TiempoEfectoFijo ?? _relojEfecto.Elapsed.TotalSeconds;

    private Rectangle ZonaEfecto()
    {
        var z = _imagen != null ? RectPagina() : ClientRectangle;
        z.Intersect(ClientRectangle);
        return z;
    }

    private void TickEfecto(object? s, EventArgs e)
    {
        if (_efecto == EfectoVisor.Ninguno || IsDisposed) { DetenerEfecto(); return; }
        var zona = ZonaEfecto();
        if (zona.Width <= 0 || zona.Height <= 0) return;
        if (_efecto == EfectoVisor.Escaneo)
        {
            // Solo se repinta la franja del haz (la de antes y la de ahora).
            var (y, _, ciclo) = PosicionEscaneo(zona);
            var franja = FranjaEscaneo(zona, y);
            var inv = _zonaEfectoAnterior.IsEmpty ? zona : Rectangle.Union(_zonaEfectoAnterior, franja);
            _zonaEfectoAnterior = franja;
            _cicloEfecto = ciclo;
            Invalidate(inv);
        }
        else Invalidate(zona);
    }

    private (float y, float fase, int ciclo) PosicionEscaneo(Rectangle zona)
    {
        double t = TiempoEfecto;
        int ciclo = (int)(t / PeriodoEscaneo);
        float fase = (float)(t % PeriodoEscaneo / PeriodoEscaneo);
        // Casi lineal (como un escáner real), apenas suavizado al empezar y terminar.
        float f = 0.8f * fase + 0.2f * (0.5f - 0.5f * MathF.Cos(MathF.PI * fase));
        return (zona.Top + f * zona.Height, fase, ciclo);
    }

    private static float Estela(Rectangle zona) => Math.Max(30, zona.Height * 0.22f);
    private static float Halo(Rectangle zona) => Math.Clamp(zona.Height * 0.03f, 10, 26);

    private static Rectangle FranjaEscaneo(Rectangle zona, float y)
    {
        int arriba = (int)(y - Estela(zona)) - 3, abajo = (int)(y + Halo(zona)) + 3;
        var r = Rectangle.FromLTRB(zona.Left, arriba, zona.Right, abajo);
        r.Intersect(zona);
        return r;
    }

    private static Color A(float alfa, Color c) => Color.FromArgb(Math.Clamp((int)alfa, 0, 255), c);

    private void DibujarEfecto(Graphics g)
    {
        if (_efecto == EfectoVisor.Ninguno) return;
        var zona = ZonaEfecto();
        if (zona.Width < 4 || zona.Height < 4) return;
        var estado = g.Save();
        g.SetClip(zona, CombineMode.Intersect);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_efecto == EfectoVisor.Escaneo) DibujarEscaneo(g, zona);
        else DibujarOcr(g, zona);
        g.Restore(estado);
    }

    /// <summary>Haz horizontal (degradado vertical) con núcleo brillante más intenso en el centro.</summary>
    private static void DibujarHaz(Graphics g, Rectangle zona, float y, float halo, Color c1, Color c2, float alfa)
    {
        var rHalo = new RectangleF(zona.X, y - halo, zona.Width, halo * 2);
        using (var b = new LinearGradientBrush(RectangleF.Inflate(rHalo, 0, 1), Color.Black, Color.Black, LinearGradientMode.Vertical))
        {
            b.InterpolationColors = new ColorBlend
            {
                Colors = new[] { A(0, c1), A(70 * alfa, c1), A(170 * alfa, c2), A(70 * alfa, c1), A(0, c1) },
                Positions = new[] { 0f, 0.3f, 0.5f, 0.7f, 1f },
            };
            g.FillRectangle(b, rHalo);
        }
        var rNucleo = new RectangleF(zona.X, y - 1.5f, zona.Width, 3f);
        using (var b = new LinearGradientBrush(RectangleF.Inflate(rNucleo, 1, 0), Color.Black, Color.Black, LinearGradientMode.Horizontal))
        {
            b.InterpolationColors = new ColorBlend
            {
                Colors = new[] { A(70 * alfa, c2), A(255 * alfa, Color.FromArgb(235, 255, 255)), A(70 * alfa, c2) },
                Positions = new[] { 0f, 0.5f, 1f },
            };
            g.FillRectangle(b, rNucleo);
        }
    }

    private void DibujarEscaneo(Graphics g, Rectangle zona)
    {
        var (y, fase, _) = PosicionEscaneo(zona);
        float alfa = Math.Clamp(Math.Min(fase / 0.05f, (1 - fase) / 0.05f), 0, 1);
        var teal = Color.FromArgb(20, 184, 166);
        var cian = Color.FromArgb(34, 211, 238);
        float estela = Estela(zona);
        var rEst = new RectangleF(zona.X, y - estela, zona.Width, estela);
        using (var b = new LinearGradientBrush(RectangleF.Inflate(rEst, 0, 1), A(0, teal), A(60 * alfa, teal), LinearGradientMode.Vertical))
            g.FillRectangle(b, rEst);
        DibujarHaz(g, zona, y, Halo(zona), teal, cian, alfa);
    }

    private void DibujarOcr(Graphics g, Rectangle zona)
    {
        double t = TiempoEfecto;
        int ciclo = (int)(t / PeriodoOcr);
        float fase = (float)(t % PeriodoOcr / PeriodoOcr);
        // El barrido pasa un poco más allá de los bordes para que todas las palabras alcancen a encenderse.
        float y = zona.Top + (fase * 1.12f - 0.04f) * zona.Height;
        float salida = fase > 0.86f ? 1 - (fase - 0.86f) / 0.14f : 1f;  // al final del ciclo se apagan suave
        var violeta = Color.FromArgb(139, 92, 246);
        var azul = Color.FromArgb(96, 165, 250);
        var texto = TextoActual;
        if (texto != null && texto.Palabras.Count > 0)
        {
            var pag = RectPagina();
            float dist = Math.Max(18, zona.Height * 0.05f);
            using var relleno = new SolidBrush(Color.Empty);
            foreach (var w in texto.Palabras)
            {
                var r = EnPantalla(w.Caja, pag);
                if (!r.IntersectsWith(zona)) continue;
                float centro = r.Y + r.Height / 2;
                if (centro > y) continue;
                float a = Math.Min(1, (y - centro) / dist);
                r.Inflate(1.5f, 1f);
                relleno.Color = A(80 * a * salida, violeta);
                g.FillRectangle(relleno, r);
                if (a < 1) { relleno.Color = A(110 * (1 - a) * salida, azul); g.FillRectangle(relleno, r); }  // destello al encenderse
            }
        }
        else
        {
            // Sin texto todavía: una banda tornasolada con chispas.
            float banda = Math.Max(40, zona.Height * 0.16f);
            var rb = new RectangleF(zona.X, y - banda, zona.Width, banda * 1.3f);
            using (var b = new LinearGradientBrush(RectangleF.Inflate(rb, 0, 1), Color.Black, Color.Black, LinearGradientMode.Vertical))
            {
                b.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { A(0, violeta), A(45 * salida, violeta), A(60 * salida, azul), A(0, azul) },
                    Positions = new[] { 0f, 0.55f, 0.77f, 1f },
                };
                g.FillRectangle(b, rb);
            }
            var azar = new Random(ciclo * 7919 + 17);
            using var pluma = new Pen(Color.White, 1.3f);
            for (int i = 0; i < 26; i++)
            {
                float sx = zona.X + (float)azar.NextDouble() * zona.Width;
                float sy = y - banda + (float)azar.NextDouble() * banda * 1.2f;
                float desfase = (float)azar.NextDouble();
                float brillo = MathF.Sin(MathF.PI * ((fase * 3 + desfase) % 1f));
                if (brillo <= 0.05f) continue;
                float tam = 2.5f + (float)azar.NextDouble() * 3.5f;
                var color = i % 3 == 0 ? Color.FromArgb(221, 214, 254) : Color.White;
                pluma.Color = A(230 * brillo * salida, color);
                g.DrawLine(pluma, sx - tam, sy, sx + tam, sy);
                g.DrawLine(pluma, sx, sy - tam, sx, sy + tam);
                using var punto = new SolidBrush(A(120 * brillo * salida, violeta));
                g.FillEllipse(punto, sx - tam * 0.5f, sy - tam * 0.5f, tam, tam);
            }
        }
        DibujarHaz(g, zona, y, Math.Clamp(zona.Height * 0.022f, 8, 18), violeta, azul, salida);
        DibujarEtiqueta(g, zona, "Reconociendo texto…", (float)t);
    }

    /// <summary>Pastilla centrada con un rótulo y un punto que late.</summary>
    private void DibujarEtiqueta(Graphics g, Rectangle zona, string texto, float t)
    {
        _fuenteEtiqueta ??= new Font("Segoe UI Semibold", 10f, FontStyle.Regular, GraphicsUnit.Point);
        var tam = g.MeasureString(texto, _fuenteEtiqueta);
        float alto = tam.Height + 12, ancho = tam.Width + alto + 10;
        var r = new RectangleF(zona.X + (zona.Width - ancho) / 2, zona.Y + (zona.Height - alto) / 2, ancho, alto);
        using var camino = new GraphicsPath();
        float d = alto;
        camino.AddArc(r.X, r.Y, d, d, 90, 180);
        camino.AddArc(r.Right - d, r.Y, d, d, 270, 180);
        camino.CloseFigure();
        using (var sombra = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
        {
            var est = g.Save(); g.TranslateTransform(0, 2); g.FillPath(sombra, camino); g.Restore(est);
        }
        using (var fondo = new SolidBrush(Color.FromArgb(232, 30, 27, 62))) g.FillPath(fondo, camino);
        using (var borde = new Pen(Color.FromArgb(170, 167, 139, 250), 1f)) g.DrawPath(borde, camino);
        float latido = 0.5f + 0.5f * MathF.Sin(t * MathF.PI * 2 / 1.1f);
        float cx = r.X + alto / 2 + 2, cy = r.Y + alto / 2, rad = 3.5f + latido * 1.5f;
        using (var aura = new SolidBrush(Color.FromArgb((int)(70 * latido), 167, 139, 250))) g.FillEllipse(aura, cx - rad * 2, cy - rad * 2, rad * 4, rad * 4);
        using (var punto = new SolidBrush(Color.FromArgb(196, 181, 253))) g.FillEllipse(punto, cx - rad, cy - rad, rad * 2, rad * 2);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var letra = new SolidBrush(Color.FromArgb(245, 243, 255));
        g.DrawString(texto, _fuenteEtiqueta, letra, r.X + alto + 4, r.Y + (alto - tam.Height) / 2);
    }
}
