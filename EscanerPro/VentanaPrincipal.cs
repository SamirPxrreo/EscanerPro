using System.Diagnostics;
using NAPS2.Images;
using NAPS2.Images.Transforms;
using NAPS2.Scan;
using NAPS2.Scan.Exceptions;

namespace EscanerPro;

public sealed class VentanaPrincipal : Form
{
    private const int TamMiniatura = 140;
    private static readonly string[] CodigosIdioma = { "spa", "eng", "spa+eng" };

    private readonly Motor _motor = new();
    private readonly Ajustes _aj = Ajustes.Cargar();
    private readonly List<ProcessedImage> _paginas = new();
    private List<ScanDevice> _dispositivos = new();
    private CancellationTokenSource? _cancelar;
    private bool _guardando;

    // Vista previa: PDF temporal regenerado cada vez que cambian las páginas.
    private readonly System.Windows.Forms.Timer _temporizadorVista = new() { Interval = 150 };
    private int _version;                 // sube con cada cambio en las páginas
    private int _versionOriginal = -1;    // versión recién abierta (sin cambios): se muestra el archivo tal cual
    private CancellationTokenSource? _ctsVista;
    private string? _vistaOcr;            // PDF con OCR de la versión _versionOcr (se reutiliza al guardar)
    private int _versionOcr = -1;
    private string _idiomaVistaOcr = "";
    private int _paginaVista;
    private static readonly string CarpetaTemporal = Path.Combine(Path.GetTempPath(), "EscanerPro");

    // Escritorio de documentos (como PaperPort) y documento abierto en el editor.
    private readonly Escritorio escritorio = new();
    private Control panelDocumento = null!;
    private bool _enEscritorio = true;
    private string? _documentoAbierto;     // PDF abierto desde el escritorio: «Guardar» lo reemplaza
    private bool _sinGuardar;

    // ── Escáner
    private readonly ComboBox cmbDriver = Combo("TWAIN", "WIA", "Red (todas)");
    private readonly ComboBox cmbDispositivo = Combo();
    private readonly Button btnBuscar = Boton("", Iconos.Actualizar);   // solo ícono: deja espacio al nombre del escáner
    // ── Escaneo
    private readonly ComboBox cmbOrigen = Combo("Vidrio", "Alimentador (ADF)", "Alimentador dúplex");
    private readonly ComboBox cmbColor = Combo("Color", "Escala de grises", "Blanco y negro");
    private readonly ComboBox cmbDpi = Combo("100", "150", "200", "300", "400", "600");
    private readonly ComboBox cmbTamano = Combo("Carta", "Oficio", "A4");
    private readonly TrackBar trkBrillo = Deslizador(-100, 100);
    private readonly TrackBar trkContraste = Deslizador(-100, 100);
    private readonly Label lblBrillo = Valor();
    private readonly Label lblContraste = Valor();
    private readonly CheckBox chkDriver = Check("Mostrar ventana del driver");
    // ── Mejoras
    private readonly CheckBox chkBlanco = Check("Quitar páginas en blanco");
    private readonly CheckBox chkEnderezar = Check("Enderezar páginas torcidas");
    private readonly CheckBox chkRecortar = Check("Recortar bordes automáticamente");
    private readonly CheckBox chkOrientacion = Check("Enderezar páginas al revés (180°)");
    // ── Texto (OCR)
    private readonly CheckBox chkOcr = Check("Reconocer texto (PDF con búsqueda)");
    private readonly ComboBox cmbIdioma = Combo("Español", "Inglés", "Español + Inglés");
    // ── Guardar
    private readonly ComboBox cmbFormato = Combo("PDF (un solo documento)", "PDF (un archivo por página)", "JPG (una imagen por página)", "PNG (una imagen por página)");
    private readonly TrackBar trkCalidad = Deslizador(30, 100);
    private readonly Label lblCalidad = Valor();
    private readonly ComboBox cmbSeparar = Combo("No separar", "En cada hoja en blanco", "En cada código de barras");
    private readonly TextBox txtCarpeta = new() { Dock = DockStyle.Fill };
    private readonly Button btnCarpeta = new BotonModerno { Icono = Iconos.AbrirCarpeta, AccessibleName = "Elegir carpeta", Size = new Size(36, 32), MinimumSize = new Size(36, 32) };
    private readonly TextBox txtNombre = new() { Dock = DockStyle.Fill };
    private readonly CheckBox chkAbrir = Check("Abrir la carpeta al guardar");
    private readonly Label lblCarpeta = new() { AutoSize = true, AutoEllipsis = false, Font = Tema.Pequena, ForeColor = Tema.TextoSecundario, Margin = new Padding(0, 7, 0, 0), MaximumSize = new Size(190, 0) };
    // ── PDF
    private readonly CheckBox chkPdfA = Check("PDF/A (para archivo a largo plazo)");
    private readonly TextBox txtContrasena = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, PlaceholderText = "Opcional" };

    // ── Barra y lista
    private readonly BotonModerno btnEscanear = Boton("Escanear", Iconos.Escanear, primario: true);
    private readonly Button btnGuardar = Boton("Guardar", Iconos.Guardar, primario: true);
    private readonly Button btnRotarIzq = Boton("90°", Iconos.Girar, espejo: true);
    private readonly Button btnRotarDer = Boton("90°", Iconos.Girar);
    private readonly Button btnRotar180 = Boton("180°", Iconos.Actualizar);
    private readonly Button btnSubir = Boton("Subir");
    private readonly Button btnBajar = Boton("Bajar");
    private readonly Button btnEliminar = Boton("Eliminar", Iconos.Eliminar);
    private readonly Button btnLimpiar = Boton("Limpiar todo");
    private readonly BotonModerno btnAbrir = Boton("Abrir PDF o imagen…", Iconos.Abrir);
    private readonly Button btnVolver = Boton("Escritorio", Iconos.Atras);
    private readonly BotonModerno btnConfiguracion = Boton("Configuración", Iconos.Ajustes);
    private readonly Button btnGuardarComo = Boton("Guardar copia", Iconos.GuardarComo);
    private readonly Button btnAbrirDoc = Boton("Abrir", Iconos.Documento);
    private readonly Button btnNuevaCarpeta = Boton("Nueva carpeta", Iconos.NuevaCarpeta);
    private readonly Button btnBorrarDoc = Boton("Eliminar", Iconos.Eliminar);
    private readonly Button btnExplorador = Boton("Ver en Explorador", Iconos.Carpeta);
    private readonly Control[] _soloDocumento = new Control[4];   // separadores de la barra del editor
    private readonly Button btnPagina = Boton("Página", Iconos.Pagina, menu: true);
    private readonly BotonModerno btnFiltros = Boton("Filtros", Iconos.Paleta, menu: true);
    private readonly ComboBox cmbFiltroEscaneo = Combo(Filtros.Todos.Select(t => t.Nombre).ToArray());
    /// <summary>Página filtrada → su imagen original (para cambiar de filtro sin acumular efectos).</summary>
    private readonly Dictionary<ProcessedImage, (ProcessedImage Original, FiltroDoc Filtro)> _filtradas = new(ReferenceEqualityComparer.Instance);
    private readonly Button btnDeshacer = Boton("Deshacer", Iconos.Deshacer);
    private readonly ContextMenuStrip menuPagina = new();
    private readonly List<List<ProcessedImage>> _deshacer = new();
    private bool _editando;
    // Editor de página: elementos agregados (firmas, texto, resaltado…) por página, aún editables.
    private readonly Dictionary<ProcessedImage, CapaAnotaciones> _capas = new(ReferenceEqualityComparer.Instance);
    private readonly Panel panelVisor = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel barraEdicion = new()
    {
        Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true,
        Padding = new Padding(10, 8, 10, 5), BackColor = Tema.FondoPanel,
    };
    private readonly Dictionary<Herramienta, BotonModerno> _botonesHerr = new();
    private readonly BotonModerno btnFirma = BotonEdicion("Firma / imagen", Iconos.Firma, menu: true);
    private readonly BotonModerno btnColor = BotonEdicion("Color", null);
    private readonly ComboBox cmbTamEdicion = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 104, Margin = new Padding(0, 2, 6, 4) };
    private readonly BotonModerno btnQuitarElem = BotonEdicion("Quitar", Iconos.Eliminar);
    private readonly BotonModerno btnVentanaAparte = BotonEdicion("Ventana aparte", Iconos.Ventana);
    private readonly BotonModerno btnOtroPrograma = BotonEdicion("Otro programa", Iconos.OtroPrograma);
    private readonly ContextMenuStrip menuFirmas = new();
    private Form? _ventanaAparte;
    private static readonly string CarpetaFirmas = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EscanerPro", "Firmas");
    private static readonly float[] Grosores = { 0.0015f, 0.003f, 0.005f, 0.008f };
    private static readonly float[] TamanosTexto = { 0.011f, 0.016f, 0.022f, 0.032f };
    private readonly VisorPaginas visor = new() { Dock = DockStyle.Fill };
    private readonly Label lblPaginas = new() { Dock = DockStyle.Top, Height = 38, Text = "PÁGINAS", ForeColor = Tema.TextoSecundario, Font = Tema.Etiqueta, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 2, 0, 0) };
    private readonly ListView lista = new()
    {
        Dock = DockStyle.Fill, View = View.LargeIcon, BackColor = Tema.Miniaturas,
        BorderStyle = BorderStyle.None, HideSelection = false, MultiSelect = true
    };
    private readonly ImageList imagenes = new() { ImageSize = new Size(TamMiniatura, TamMiniatura), ColorDepth = ColorDepth.Depth32Bit };
    private readonly Label lblVacio = new MensajeVacio
    {
        Text = "Coloca las hojas en la impresora y pulsa «Escanear».\n\nAquí verás cada página tal como quedará en el PDF.\nCtrl+rueda: zoom · doble clic: ajustar al ancho · RePág/AvPág: cambiar de página.\n\nTambién puedes abrir un PDF existente para corregirlo.",
        Dock = DockStyle.Fill, Icono = Iconos.Escanear,
    };
    private readonly Label lblEstado = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, ForeColor = Tema.TextoSecundario };
    private readonly BarraProgresoAnimada barra = new() { Visible = false, Dock = DockStyle.Right, Width = 170 };
    private readonly ToolTip ayuda = new() { AutoPopDelay = 15000 };

    // ── Diseño: encabezado, línea de progreso bajo la barra, barra de estado y avisos flotantes
    private readonly Encabezado encabezado = new();
    private readonly BarraProgresoAnimada lineaProgreso = new() { Dock = DockStyle.Top, Height = 3, LineaInactiva = true, MostrarPista = false };
    private readonly BarraEstadoModerna barraEstado = new();
    private readonly Notificacion notificacion = new();
    private readonly Panel _area = new() { Dock = DockStyle.Fill, BackColor = Tema.Fondo };

    public VentanaPrincipal()
    {
        Text = "EscanerPro";
        Font = Tema.Normal;
        ForeColor = Tema.Texto;
        BackColor = Tema.Fondo;
        DoubleBuffered = true;
        Size = new Size(1360, 860);
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { /* sin ícono: no es crítico */ }
        lista.LargeImageList = imagenes;
        Tema.EstiloExplorador(lista);

        panelDocumento = ConstruirCentro();
        _area.Controls.Add(panelDocumento);
        _area.Controls.Add(escritorio);
        Controls.Add(_area);
        Controls.Add(ConstruirPanelIzquierdo());
        Controls.Add(lineaProgreso);
        Controls.Add(ConstruirBarraHerramientas());
        Controls.Add(ConstruirEncabezado());
        Controls.Add(BarraEstado(lblEstado, barra));

        ayuda.SetToolTip(btnBuscar, "Buscar escáneres otra vez (por ejemplo, si acabas de encender una impresora).");
        btnBuscar.AccessibleName = "Buscar escáneres";
        ayuda.SetToolTip(chkOcr, "Convierte el texto de las páginas en texto real: podrás buscar (Ctrl+F), seleccionar y copiar dentro del PDF.");
        ayuda.SetToolTip(cmbSeparar, "Escanea muchos documentos de una vez poniendo una hoja separadora entre ellos.\nLa hoja separadora no se guarda. Con código de barras, el texto del código se usa como nombre del archivo.");
        ayuda.SetToolTip(chkOrientacion, "Después de escanear, lee cada página y gira 180° las que salieron al revés\n(pasa a veces en dúplex según cómo entra la hoja). Las hojas sin texto no se tocan. Ctrl+Z lo deshace.");
        ayuda.SetToolTip(chkRecortar, "Quita los bordes negros o grises que quedan alrededor de la hoja.");
        ayuda.SetToolTip(txtContrasena, "Si escribes una contraseña, el PDF pedirá esa contraseña para abrirse.");

        CargarAjustes();
        ConectarEventos();
        ActualizarDependencias();
        ModoEscritorio(true);
        Estado("Listo.");
        // Entrada suave de la ventana (si Windows tiene las animaciones activadas).
        if (Tema.Animaciones) Opacity = 0;
        Shown += (_, _) => AparecerSuave();
        Shown += async (_, _) =>
        {
            escritorio.Iniciar(CarpetaGuardado);
            await BuscarDispositivos();
            await Task.Delay(1500);
            await BuscarActualizacion();
            if (!IsDisposed && Visible) await RevisarDriverImpresion();
        };
    }

    // ───────────────────────── Construcción de la interfaz ─────────────────────────

    private Control ConstruirEncabezado()
    {
        encabezado.Subtitulo = "Escritorio de documentos";
        encabezado.Estado("Buscando escáner…", Iconos.Escaner, true);
        return encabezado;
    }

    private Control ConstruirBarraHerramientas()
    {
        var p = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true,
            Padding = new Padding(12, 9, 12, 5), BackColor = Tema.Superficie,
        };
        for (int i = 0; i < _soloDocumento.Length; i++) _soloDocumento[i] = Separador();
        p.Controls.AddRange(new Control[]
        {
            btnVolver, _soloDocumento[0], btnEscanear, btnGuardar, btnGuardarComo,
            _soloDocumento[1], btnRotarIzq, btnRotarDer, btnRotar180, btnPagina, btnFiltros,
            _soloDocumento[2], btnDeshacer, btnEliminar,
            // Solo en el escritorio:
            btnAbrirDoc, btnNuevaCarpeta, btnBorrarDoc, btnExplorador,
            _soloDocumento[3], btnAbrir, btnConfiguracion,
        });
        btnVolver.Font = Tema.Semibold;
        ((BotonModerno)btnEliminar).ColorIcono = Tema.Peligro;
        ((BotonModerno)btnBorrarDoc).ColorIcono = Tema.Peligro;
        ayuda.SetToolTip(btnRotarIzq, "Girar 90° a la izquierda las páginas seleccionadas.");
        ayuda.SetToolTip(btnRotarDer, "Girar 90° a la derecha las páginas seleccionadas.");
        ayuda.SetToolTip(btnRotar180, "Girar 180° las páginas seleccionadas.");
        ayuda.SetToolTip(btnDeshacer, "Deshacer el último cambio (Ctrl+Z).");
        ayuda.SetToolTip(btnVolver, "Cerrar el documento y volver al escritorio de documentos.");
        ayuda.SetToolTip(btnConfiguracion, "Carpeta donde se guardan los escaneos y actualizaciones.");
        return p;
    }

    private Control ConstruirPanelIzquierdo()
    {
        cmbDispositivo.DropDownWidth = 320;
        cmbFormato.DropDownWidth = 260;
        cmbSeparar.DropDownWidth = 240;
        const int anchoPanel = 364;

        var contenedor = new Panel
        {
            Dock = DockStyle.Left, Width = anchoPanel + SystemInformation.VerticalScrollBarWidth, AutoScroll = true,
            BackColor = Tema.FondoPanel, Padding = new Padding(8, 6, 8, 10),
        };
        // Las tarjetas se apilan arriba (se agregan al revés porque el anclado arriba apila hacia abajo).
        var tarjetas = new List<Control>();
        TableLayoutPanel Tarjeta(string titulo, string icono)
        {
            var t = new TableLayoutPanel
            {
                Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = Padding.Empty, Margin = Padding.Empty, BackColor = Tema.Superficie,
            };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));   // las etiquetas nunca se parten
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var tarjeta = new PanelTarjeta(titulo, icono) { Dock = DockStyle.Top };
            tarjeta.Tag = t;
            tarjetas.Add(tarjeta);
            return t;
        }

        var t1 = Tarjeta("Escáner", Iconos.Escaner);
        Fila(t1, "Tipo", cmbDriver);
        Fila(t1, "Dispositivo", Par(cmbDispositivo, btnBuscar));
        Fila(t1, "Origen", cmbOrigen);

        var t2 = Tarjeta("Escaneo", Iconos.Ajustes);
        Fila(t2, "Documento", ConstruirModoDocumento());
        Fila(t2, "Color", cmbColor);
        Fila(t2, "Resolución", cmbDpi);
        Fila(t2, "Tamaño", cmbTamano);
        Fila(t2, "Brillo", Par(trkBrillo, lblBrillo, 50));
        Fila(t2, "Contraste", Par(trkContraste, lblContraste, 50));
        FilaCompleta(t2, chkDriver);

        var t3 = Tarjeta("Mejoras de imagen", Iconos.Mejorar);
        FilaCompleta(t3, chkBlanco);
        FilaCompleta(t3, chkEnderezar);
        FilaCompleta(t3, chkRecortar);
        FilaCompleta(t3, chkOrientacion);
        Fila(t3, "Filtro", cmbFiltroEscaneo);

        var t4 = Tarjeta("Texto (OCR)", Iconos.Texto);
        FilaCompleta(t4, chkOcr);
        Fila(t4, "Idioma", cmbIdioma);

        var t5 = Tarjeta("Guardar como", Iconos.Guardar);
        Fila(t5, "Formato", cmbFormato);
        Fila(t5, "Calidad JPG", Par(trkCalidad, lblCalidad, 50));
        Fila(t5, "Separar", cmbSeparar);
        Fila(t5, "Carpeta", lblCarpeta);
        FilaCompleta(t5, Nota("Para cambiar la carpeta: botón «Configuración» arriba."));
        Fila(t5, "Nombre", new CampoTexto(txtNombre));
        FilaCompleta(t5, Nota("Usa {fecha} y {hora} en el nombre."));
        FilaCompleta(t5, chkAbrir);

        var t6 = Tarjeta("Opciones de PDF", Iconos.Candado);
        FilaCompleta(t6, chkPdfA);
        Fila(t6, "Contraseña", new CampoTexto(txtContrasena));

        for (int i = tarjetas.Count - 1; i >= 0; i--)
        {
            var tarjeta = (PanelTarjeta)tarjetas[i];
            var t = (TableLayoutPanel)tarjeta.Tag!;
            t.RowStyles.Clear();
            for (int r = 0; r < t.RowCount; r++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tarjeta.Contenido = t;
            contenedor.Controls.Add(tarjeta);
        }
        RuedaSoloDesplaza(contenedor, contenedor);
        return contenedor;
    }

    private Control ConstruirCentro()
    {
        // [miniaturas] | [vista previa del PDF]
        var centro = new Panel { Dock = DockStyle.Fill, BackColor = Tema.Visor };
        var columna = new Panel { Dock = DockStyle.Left, Width = 200, BackColor = lista.BackColor };
        lblPaginas.BackColor = lista.BackColor;
        lblPaginas.Paint += (_, e) => e.Graphics.FillRectangle(Pinceles.De(Tema.Borde), 12, lblPaginas.Height - 1, lblPaginas.Width - 24, 1);
        columna.Controls.Add(lista);
        columna.Controls.Add(lblPaginas);
        lblVacio.BackColor = Tema.Fondo;
        panelVisor.Controls.Add(visor);
        panelVisor.Controls.Add(ConstruirBarraEdicion());
        centro.Controls.Add(panelVisor);
        centro.Controls.Add(new Splitter { Dock = DockStyle.Left, Width = 3, BackColor = Tema.Borde });
        centro.Controls.Add(columna);
        centro.Controls.Add(lblVacio);
        lblVacio.BringToFront();
        return centro;
    }

    // ───────────────────────── Vista de página (visor propio) ─────────────────────────
    // Se dibuja directamente la imagen de la página (ya está en memoria): no se genera un PDF ni se
    // carga un navegador para verla, así que cambiar de página, rotar o abrir un documento es casi
    // instantáneo. Las imágenes ya preparadas se guardan en una caché y se adelantan las vecinas.

    private const int TamVista = 2000;   // px del lado mayor (suficiente para pantalla con zoom)
    private readonly Dictionary<ProcessedImage, Bitmap> _cacheVista = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ProcessedImage, Task<Bitmap>> _preparando = new(ReferenceEqualityComparer.Instance);

    /// <summary>Marca que las páginas cambiaron; la vista se actualiza tras una pausa muy corta.</summary>
    private void PedirVista()
    {
        _version++;
        _temporizadorVista.Stop();
        _temporizadorVista.Start();
    }

    private async Task RefrescarVista()
    {
        _ctsVista?.Cancel();
        var cts = _ctsVista = new CancellationTokenSource();
        int version = _version;
        PurgarCacheVista();
        if (_paginas.Count == 0) { visor.Mostrar(null, "", true, TextoVacio); return; }
        await MostrarPagina(_paginaVista, volverArriba: false);

        // El OCR se prepara en segundo plano (sin mostrarse) para que «Guardar» sea inmediato.
        // Se espera a que el usuario deje de hacer cambios para no repetirlo con cada giro.
        if (!chkOcr.Checked || version == _versionOriginal) return;
        var copia = new List<ProcessedImage>();
        try
        {
            await Task.Delay(2500, cts.Token);
            if (version != _version) return;
            copia = _paginas.Select(p => p.Clone()).ToList();
            var idioma = CodigosIdioma[Math.Max(cmbIdioma.SelectedIndex, 0)];
            var conOcr = Path.Combine(CarpetaTemporal, $"vista_{version}_ocr.pdf");
            Directory.CreateDirectory(CarpetaTemporal);
            await _motor.ExportarPdf(copia, conOcr, idioma);
            if (cts.IsCancellationRequested || version != _version) return;
            _vistaOcr = conOcr;
            _versionOcr = version;
            _idiomaVistaOcr = idioma;
        }
        catch (OperationCanceledException) { /* llegó un cambio más nuevo */ }
        catch (Exception ex) { Registro.Escribir("OCR en segundo plano: " + ex.Message); }
        finally
        {
            foreach (var c in copia) c.Dispose();
            BorrarVistasViejas();
        }
    }

    private void IrAPagina(int indice) => _ = MostrarPagina(indice, volverArriba: true);

    private async Task MostrarPagina(int indice, bool volverArriba)
    {
        if (_paginas.Count == 0) { visor.Mostrar(null, "", true, TextoVacio); return; }
        indice = Math.Clamp(indice, 0, _paginas.Count - 1);
        bool otra = indice != _paginaVista;
        _paginaVista = indice;
        var pagina = _paginas[indice];
        string rotulo = $"Página {indice + 1} de {_paginas.Count}";
        if (!_cacheVista.TryGetValue(pagina, out var bmp))
        {
            // Al cambiar de página se avisa; si es la misma (p. ej. recién girada) se deja la imagen anterior mientras tanto.
            if (otra || volverArriba) visor.Mostrar(null, rotulo, true, "Cargando página…");
            try { bmp = await PrepararVista(pagina); }
            catch (Exception ex) { Registro.Escribir("Vista de página: " + ex); visor.Mostrar(null, rotulo, true, "No se pudo mostrar la página."); return; }
            if (_paginaVista != indice || indice >= _paginas.Count || !ReferenceEquals(_paginas[indice], pagina)) return; // ya se pidió otra
        }
        visor.Mostrar(bmp, rotulo, volverArriba || otra, capa: CapaDe(pagina));
        // Adelantar las páginas vecinas para que pasar de página sea instantáneo.
        foreach (var j in new[] { indice + 1, indice - 1, indice + 2 })
            if (j >= 0 && j < _paginas.Count) { try { await PrepararVista(_paginas[j]); } catch { } }
    }

    private Task<Bitmap> PrepararVista(ProcessedImage pagina)
    {
        if (_cacheVista.TryGetValue(pagina, out var listo)) return Task.FromResult(listo);
        if (_preparando.TryGetValue(pagina, out var enCurso)) return enCurso;
        var clon = pagina.Clone();
        // La imagen puede estar ocupada un instante por otra tarea (miniatura, guardado, orientación):
        // GDI+ responde «Bitmap region is already locked»; se reintenta en vez de fallar.
        var tarea = Task.Run(async () =>
        {
            using (clon)
                for (int intento = 1; ; intento++)
                {
                    try { return Herramientas.Vista(clon, TamVista); }
                    catch (InvalidOperationException) when (intento < 6) { await Task.Delay(120 * intento); }
                }
        });
        _preparando[pagina] = tarea;
        return Completar();

        async Task<Bitmap> Completar()
        {
            try
            {
                var b = await tarea;
                if (_paginas.Contains(pagina)) _cacheVista[pagina] = b;
                return b;
            }
            finally { _preparando.Remove(pagina); }
        }
    }

    /// <summary>Libera las imágenes de páginas que ya no existen (rotadas, eliminadas, documento cerrado).</summary>
    private void PurgarCacheVista()
    {
        var vivas = new HashSet<ProcessedImage>(_paginas, ReferenceEqualityComparer.Instance);
        foreach (var k in _cacheVista.Keys.Where(k => !vivas.Contains(k)).ToList())
        {
            visor.Olvidar(_cacheVista[k]);
            _cacheVista[k].Dispose();
            _cacheVista.Remove(k);
        }
        // Tope de memoria: unas 30 páginas preparadas (~12 MB cada una); se sueltan las más lejanas.
        if (_cacheVista.Count > 30)
            foreach (var k in _cacheVista.Keys.OrderByDescending(k => Math.Abs(_paginas.IndexOf(k) - _paginaVista)).Take(_cacheVista.Count - 30).ToList())
            {
                visor.Olvidar(_cacheVista[k]);
                _cacheVista[k].Dispose();
                _cacheVista.Remove(k);
            }
    }

    private void BorrarVistasViejas()
    {
        try
        {
            foreach (var f in Directory.GetFiles(CarpetaTemporal, "vista_*.pdf"))
                if (!string.Equals(f, _vistaOcr, StringComparison.OrdinalIgnoreCase))
                    try { File.Delete(f); } catch { /* en uso */ }
        }
        catch { }
    }

    // ───────────────────────── Editor de página (firmas, texto, resaltado…) ─────────────────────────

    /// <summary>Selector visible «Unido / Por página» (equivale a PDF único o un PDF por página en Formato).</summary>
    private Control ConstruirModoDocumento()
    {
        var unido = BotonEdicion("Unido", Iconos.Documento);
        var sueltas = BotonEdicion("Por página", Iconos.Pagina);
        ayuda.SetToolTip(unido, "Todas las hojas escaneadas quedan en un solo PDF (recomendado).");
        ayuda.SetToolTip(sueltas, "Cada hoja escaneada se guarda como un PDF aparte.");
        void Marcar() { unido.Activo = cmbFormato.SelectedIndex <= 0; sueltas.Activo = cmbFormato.SelectedIndex >= 1; }
        unido.Click += (_, _) => cmbFormato.SelectedIndex = 0;
        sueltas.Click += (_, _) => { if (cmbFormato.SelectedIndex < 1) cmbFormato.SelectedIndex = 1; };
        cmbFormato.SelectedIndexChanged += (_, _) => Marcar();
        var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, BackColor = Color.Transparent };
        p.Controls.Add(unido);
        p.Controls.Add(sueltas);
        Marcar();
        return p;
    }

    private static BotonModerno BotonEdicion(string texto, string? icono, bool menu = false) => new()
    {
        Text = texto, Icono = icono, Menu = menu, Estilo = EstiloBoton.Herramienta, AutoSize = true,
        MinimumSize = new Size(0, Tema.AltoBotonHerramienta), Height = Tema.AltoBotonHerramienta, Margin = new Padding(0, 0, 4, 4),
    };

    /// <summary>
    /// Agrega a la barra del editor un botón que elige una herramienta del visor (queda resaltado mientras
    /// está activa). Con <paramref name="despuesDe"/> se coloca justo detrás del botón de esa herramienta;
    /// si no, al final de lo agregado hasta ahora.
    /// </summary>
    private BotonModerno AgregarHerramienta(Herramienta h, string texto, string ayudaTexto, string? icono = null, Herramienta? despuesDe = null)
    {
        var b = BotonEdicion(texto, icono);
        b.Click += (_, _) => { visor.Herramienta = h; visor.Focus(); ActualizarBarraEdicion(); };
        ayuda.SetToolTip(b, ayudaTexto);
        _botonesHerr[h] = b;
        barraEdicion.Controls.Add(b);
        if (despuesDe is { } d && _botonesHerr.TryGetValue(d, out var previo))
            barraEdicion.Controls.SetChildIndex(b, barraEdicion.Controls.GetChildIndex(previo) + 1);
        return b;
    }

    private Control ConstruirBarraEdicion()
    {
        Control Sep() => new Label { Width = 1, Height = 22, BackColor = Tema.BordeFuerte, Margin = new Padding(5, 5, 9, 0) };
        barraEdicion.Paint += (_, e) => e.Graphics.FillRectangle(Pinceles.De(Tema.Borde), 0, barraEdicion.Height - 1, barraEdicion.Width, 1);

        AgregarHerramienta(Herramienta.Seleccionar, "Seleccionar", "Selecciona, mueve y cambia el tamaño de lo agregado.\nArrastrar en una zona vacía desplaza la página.", Iconos.Seleccionar);
        barraEdicion.Controls.Add(btnFirma);
        ayuda.SetToolTip(btnFirma, "Inserta una firma o imagen (PNG, JPG) y luego muévela o cámbiale el tamaño.\nEl fondo blanco se vuelve transparente.");
        AgregarHerramienta(Herramienta.Texto, "Texto", "Haz clic donde quieras escribir. Ctrl+Enter o Esc para terminar.\nDoble clic sobre un texto para corregirlo.", Iconos.Texto);
        AgregarHerramienta(Herramienta.Resaltar, "Resaltar", "Arrastra sobre el texto para resaltarlo como con un marcador.", Iconos.Resaltar);
        AgregarHerramienta(Herramienta.Lapiz, "Lápiz", "Dibuja a mano alzada (también sirve para firmar con el ratón).", Iconos.Lapiz);
        AgregarHerramienta(Herramienta.Rectangulo, "Rectángulo", "Arrastra para encerrar algo en un recuadro.", Iconos.Rectangulo);
        AgregarHerramienta(Herramienta.Corrector, "Corrector", "Tapa con blanco lo que no quieres que se vea\n(para reemplazar un texto: corrector y luego Texto encima).", Iconos.Corrector);
        barraEdicion.Controls.Add(Sep());
        AgregarHerramienta(Herramienta.SeleccionarTexto, "Seleccionar texto", "Selecciona y copia el texto de la página (Ctrl+C), como en un lector de PDF.\nLa primera vez la página se lee con reconocimiento de texto (unos segundos).", "");
        AgregarHerramienta(Herramienta.EditarTexto, "Editar texto", "Haz clic en una línea del documento para reescribirla con la misma letra, tamaño y color.\nDéjala vacía para borrarla. Enter para aceptar, Esc para cancelar.", "");
        barraEdicion.Controls.Add(Sep());
        barraEdicion.Controls.Add(btnColor);
        ayuda.SetToolTip(btnColor, "Color del texto, lápiz y rectángulo (y del elemento seleccionado).");
        EstiloCombo.Aplicar(cmbTamEdicion);
        cmbTamEdicion.Items.AddRange(new object[] { "Pequeño", "Normal", "Grande", "Muy grande" });
        cmbTamEdicion.SelectedIndex = 1;
        barraEdicion.Controls.Add(cmbTamEdicion);
        ayuda.SetToolTip(cmbTamEdicion, "Tamaño de la letra y grosor del trazo (y del elemento seleccionado).");
        barraEdicion.Controls.Add(btnQuitarElem);
        ayuda.SetToolTip(btnQuitarElem, "Quita el elemento seleccionado (tecla Supr).");
        barraEdicion.Controls.Add(Sep());
        barraEdicion.Controls.Add(btnVentanaAparte);
        ayuda.SetToolTip(btnVentanaAparte, "Abre el editor en una ventana propia, más grande. Al cerrarla vuelve aquí.");
        barraEdicion.Controls.Add(btnOtroPrograma);
        ayuda.SetToolTip(btnOtroPrograma, "Abre el PDF en tu programa de PDF habitual, para funciones que EscanerPro no tiene.");
        ActualizarBarraEdicion();
        return barraEdicion;
    }

    private void ConectarEditor()
    {
        visor.Editado += () => { _sinGuardar = true; ActualizarBotones(); };
        visor.SeleccionCambiada += ActualizarBarraEdicion;
        visor.MenuElemento += (el, punto) => MenuDeElemento(el).Show(visor, punto);
        visor.KeyDown += (_, e) => { if (e.Control && e.KeyCode == Keys.Z) { Deshacer(); e.Handled = true; } };
        btnFirma.Click += (_, _) => { ArmarMenuFirmas(); menuFirmas.Show(btnFirma, new Point(0, btnFirma.Height)); };
        btnQuitarElem.Click += (_, _) => visor.BorrarSeleccion();
        btnColor.Click += (_, _) =>
        {
            using var d = new ColorDialog { Color = visor.ColorActual, FullOpen = true };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            visor.ColorActual = d.Color;
            if (visor.Seleccionado is AnotTexto or AnotTrazo or AnotRectangulo or AnotResaltado)
                visor.ModificarSeleccion(a => a.Color = d.Color);
            ActualizarBarraEdicion();
        };
        cmbTamEdicion.SelectedIndexChanged += (_, _) =>
        {
            int i = Math.Max(0, cmbTamEdicion.SelectedIndex);
            visor.GrosorActual = Grosores[i];
            visor.TamTextoActual = TamanosTexto[i];
            switch (visor.Seleccionado)
            {
                case AnotTexto t when Math.Abs(t.TamFuente - TamanosTexto[i]) > 1e-5:
                    visor.ModificarSeleccion(a => ((AnotTexto)a).TamFuente = TamanosTexto[i]); break;
                case AnotTrazo z when Math.Abs(z.Grosor - Grosores[i]) > 1e-5:
                    visor.ModificarSeleccion(a => ((AnotTrazo)a).Grosor = Grosores[i]); break;
                case AnotRectangulo r when Math.Abs(r.Grosor - Grosores[i]) > 1e-5:
                    visor.ModificarSeleccion(a => ((AnotRectangulo)a).Grosor = Grosores[i]); break;
            }
        };
        visor.TextoNecesario += async (_, _) => await ReconocerPaginaVisible();
        btnVentanaAparte.Click += (_, _) => AlternarVentanaAparte();
        btnOtroPrograma.Click += async (_, _) => await AbrirEnOtroPrograma();
    }

    private void ActualizarBarraEdicion()
    {
        foreach (var (h, b) in _botonesHerr) b.Activo = visor.Herramienta == h;
        btnColor.ColorMuestra = visor.ColorActual;
        btnQuitarElem.Enabled = visor.Seleccionado != null;
        btnVentanaAparte.Text = _ventanaAparte != null ? "Volver a la ventana principal" : "Ventana aparte";
    }

    /// <summary>Lee con OCR la página que se está viendo (para seleccionar o editar su texto).</summary>
    private async Task ReconocerPaginaVisible()
    {
        var capa = visor.Capa;
        if (capa == null || capa.Texto != null || _paginaVista < 0 || _paginaVista >= _paginas.Count) return;
        var pagina = _paginas[_paginaVista];
        if (!ReferenceEquals(CapaDe(pagina), capa)) return;
        var idioma = CodigosIdioma[Math.Max(cmbIdioma.SelectedIndex, 0)];
        visor.IniciarEfecto(EfectoVisor.Ocr);
        Estado("Reconociendo el texto de la página…");
        try
        {
            using var copia = pagina.Clone();
            capa.Texto = await OcrTexto.Reconocer(_motor, copia, idioma, CancellationToken.None);
            Estado($"Texto reconocido: {capa.Texto.Lineas.Count} línea(s).");
        }
        catch (Exception ex)
        {
            Registro.Escribir("OCR de la página: " + ex);
            Estado("No se pudo reconocer el texto de esta página.");
        }
        finally { visor.DetenerEfecto(); }
        if (ReferenceEquals(visor.Capa, capa)) visor.TextoListo();
    }

    private CapaAnotaciones CapaDe(ProcessedImage p)
    {
        if (!_capas.TryGetValue(p, out var c)) _capas[p] = c = new CapaAnotaciones();
        return c;
    }

    /// <summary>
    /// Estampa en las páginas los elementos agregados (al guardar, o antes de girar, recortar, mover…
    /// porque esas operaciones cambian la página). Las páginas sin elementos no se tocan.
    /// </summary>
    private async Task AplanarAnotaciones()
    {
        visor.TerminarTexto();
        var pendientes = Enumerable.Range(0, _paginas.Count)
            .Where(i => _capas.TryGetValue(_paginas[i], out var c) && c.Items.Count > 0).ToList();
        // El texto reconocido sigue valiendo para las páginas que no cambian.
        var textos = new List<(ProcessedImage, TextoPagina)>();
        foreach (var (p, c) in _capas)
            if (c.Texto != null && c.Items.Count == 0) textos.Add((p, c.Texto));
        void Conservar() { _capas.Clear(); foreach (var (p, t) in textos) if (_paginas.Contains(p)) CapaDe(p).Texto = t; }
        if (pendientes.Count == 0) { Conservar(); return; }
        bool estabaEditando = _editando;
        _editando = true;
        Ocupado(true, $"Aplicando firmas y anotaciones ({pendientes.Count} página(s))…");
        try
        {
            foreach (int i in pendientes)
            {
                var vieja = _paginas[i];
                var nueva = await Herramientas.EstamparAnotaciones(_motor, vieja, _capas[vieja]);
                _paginas[i] = nueva;
                vieja.Dispose();
            }
        }
        catch (Exception ex)
        {
            Registro.Escribir("Error al aplicar anotaciones: " + ex);
            Aviso("No se pudieron aplicar las anotaciones:\n\n" + ex.Message);
        }
        finally
        {
            _editando = estabaEditando;
            Ocupado(false);
        }
        Conservar();
        RedibujarLista(lista.SelectedIndices.Cast<int>().ToArray());
    }

    // ── Firmas e imágenes ──

    private void ArmarMenuFirmas()
    {
        foreach (ToolStripItem it in menuFirmas.Items) it.Image?.Dispose();
        menuFirmas.Items.Clear();
        menuFirmas.Items.Add("Insertar imagen desde un archivo…", null, (_, _) => InsertarImagenDesdeArchivo());
        var firmas = Directory.Exists(CarpetaFirmas)
            ? Directory.GetFiles(CarpetaFirmas).Where(EsImagen).OrderByDescending(File.GetLastWriteTime).ToList()
            : new List<string>();
        if (firmas.Count > 0)
        {
            menuFirmas.Items.Add(new ToolStripSeparator());
            menuFirmas.Items.Add(new ToolStripMenuItem("Mis firmas") { Enabled = false });
            foreach (var f in firmas)
            {
                Image? mini = null;
                try { using var b = CargarImagen(f); mini = MiniaturaFirma(b); } catch { continue; }
                var it = new ToolStripMenuItem(Path.GetFileNameWithoutExtension(f), mini, (_, _) => InsertarImagen(f)) { ImageScaling = ToolStripItemImageScaling.None };
                menuFirmas.Items.Add(it);
            }
        }
        menuFirmas.Items.Add(new ToolStripSeparator());
        menuFirmas.Items.Add("Abrir la carpeta de Mis firmas", null, (_, _) =>
        {
            Directory.CreateDirectory(CarpetaFirmas);
            Process.Start(new ProcessStartInfo(CarpetaFirmas) { UseShellExecute = true });
        });
    }

    private static bool EsImagen(string f) =>
        Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff";

    /// <summary>Carga una imagen sin dejar el archivo bloqueado.</summary>
    private static Bitmap CargarImagen(string ruta)
    {
        using var fs = new MemoryStream(File.ReadAllBytes(ruta));
        using var img = Image.FromStream(fs);
        var b = new Bitmap(img.Width, img.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        b.SetResolution(img.HorizontalResolution, img.VerticalResolution);
        using var g = Graphics.FromImage(b);
        g.DrawImage(img, 0, 0, img.Width, img.Height);
        return b;
    }

    private static Bitmap MiniaturaFirma(Bitmap b)
    {
        const int ancho = 120, alto = 40;
        var m = new Bitmap(ancho, alto);
        using var g = Graphics.FromImage(m);
        g.Clear(Color.White);
        float esc = Math.Min((float)ancho / b.Width, (float)alto / b.Height);
        float w = b.Width * esc, h = b.Height * esc;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.DrawImage(b, (ancho - w) / 2, (alto - h) / 2, w, h);
        return m;
    }

    private string? _ultimaCarpetaImagen;

    private void InsertarImagenDesdeArchivo()
    {
        using var d = new OpenFileDialog
        {
            Title = "Insertar firma o imagen",
            Filter = "Imágenes|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|Todos los archivos|*.*",
            InitialDirectory = _ultimaCarpetaImagen ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _ultimaCarpetaImagen = Path.GetDirectoryName(d.FileName);
        InsertarImagen(d.FileName);
    }

    private void InsertarImagen(string ruta)
    {
        if (_paginas.Count == 0) { Estado("Primero abre o escanea un documento."); return; }
        Bitmap img;
        try { img = CargarImagen(ruta); }
        catch (Exception ex) { Aviso($"No se pudo abrir la imagen «{Path.GetFileName(ruta)}».\n\n{ex.Message}"); return; }
        // Tamaño inicial: 30 % del ancho de la página (o menos si es muy alta), conservando su forma.
        float aspectoPagina = visor.Aspecto;                     // alto/ancho de la página
        float ancho = 0.30f, alto = ancho * img.Height / img.Width / aspectoPagina;
        if (alto > 0.4f) { ancho *= 0.4f / alto; alto = 0.4f; }
        var c = visor.CentroVisible();
        var a = new AnotImagen
        {
            Original = img,
            FondoTransparente = !TieneTransparencia(img),
            Caja = new RectangleF(Math.Clamp(c.X - ancho / 2, 0, 1 - ancho), Math.Clamp(c.Y - alto / 2, 0, 1 - alto), ancho, alto),
        };
        visor.Agregar(a);
        visor.Focus();
        Estado("Imagen insertada: arrástrala para moverla y usa las esquinas para cambiar el tamaño (Shift: libre). Clic derecho: más opciones.");
    }

    private static bool TieneTransparencia(Bitmap b)
    {
        // Muestreo rápido: ¿hay píxeles transparentes? (PNG con fondo ya transparente)
        int pasoX = Math.Max(1, b.Width / 60), pasoY = Math.Max(1, b.Height / 60);
        for (int y = 0; y < b.Height; y += pasoY)
            for (int x = 0; x < b.Width; x += pasoX)
                if (b.GetPixel(x, y).A < 250) return true;
        return false;
    }

    private ContextMenuStrip MenuDeElemento(Anotacion el)
    {
        var m = new ContextMenuStrip();
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        if (el is AnotTexto)
        {
            var neg = new ToolStripMenuItem("Negrita") { Checked = ((AnotTexto)el).Negrita };
            neg.Click += (_, _) => visor.ModificarSeleccion(a => ((AnotTexto)a).Negrita = !((AnotTexto)a).Negrita);
            m.Items.Add(neg);
        }
        if (el is AnotImagen img)
        {
            var fondo = new ToolStripMenuItem("Fondo blanco transparente") { Checked = img.FondoTransparente };
            fondo.Click += (_, _) => visor.ModificarSeleccion(a => ((AnotImagen)a).FondoTransparente = !((AnotImagen)a).FondoTransparente);
            m.Items.Add(fondo);
            m.Items.Add("Guardar en «Mis firmas»…", null, (_, _) => GuardarEnFirmas(img));
            m.Items.Add("Tamaño original de la imagen", null, (_, _) => visor.ModificarSeleccion(a =>
            {
                // A la resolución real de la imagen respecto de la página (aprox. 8,5 pulgadas de ancho).
                float dpi = Math.Max(72f, img.Original.HorizontalResolution);
                float w = img.Original.Width / dpi / 8.5f, h = w * img.Original.Height / img.Original.Width / visor.Aspecto;
                a.Caja = new RectangleF(a.Caja.X, a.Caja.Y, Math.Min(1, w), Math.Min(1, h));
            }));
        }
        if (el is AnotTexto or AnotTrazo or AnotRectangulo or AnotResaltado)
            m.Items.Add("Cambiar color…", null, (_, _) =>
            {
                using var d = new ColorDialog { Color = el.Color, FullOpen = true };
                if (d.ShowDialog(this) == DialogResult.OK) visor.ModificarSeleccion(a => a.Color = d.Color);
            });
        if (m.Items.Count > 0) m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Traer al frente", null, (_, _) => visor.TraerAlFrente());
        m.Items.Add("Duplicar", null, (_, _) =>
        {
            var copia = el.Clonar();
            copia.Caja.Offset(0.02f, 0.02f);
            visor.Agregar(copia);
        });
        m.Items.Add("Eliminar", null, (_, _) => visor.BorrarSeleccion());
        return m;
    }

    private void GuardarEnFirmas(AnotImagen img)
    {
        var nombre = Microsoft.VisualBasic.Interaction.InputBox("Nombre para esta firma o imagen:", "Guardar en Mis firmas", "Mi firma");
        if (string.IsNullOrWhiteSpace(nombre)) return;
        foreach (var c in Path.GetInvalidFileNameChars()) nombre = nombre.Replace(c, '_');
        Directory.CreateDirectory(CarpetaFirmas);
        var ruta = Motor.RutaLibre(CarpetaFirmas, nombre.Trim(), ".png");
        img.Imagen.Save(ruta, System.Drawing.Imaging.ImageFormat.Png); // ya con el fondo transparente si está activado
        Estado($"Guardada en Mis firmas: {Path.GetFileName(ruta)}. La encontrarás en «Firma / imagen».");
        Notificar("Guardada en Mis firmas", Path.GetFileName(ruta), TipoAviso.Exito);
    }

    // ── Ventana aparte y otro programa ──

    /// <summary>Pasa el editor (barra + página) a una ventana propia grande; al cerrarla vuelve a su lugar.</summary>
    private void AlternarVentanaAparte()
    {
        if (_ventanaAparte != null) { _ventanaAparte.Close(); return; }
        var padre = panelVisor.Parent!;
        int indice = padre.Controls.GetChildIndex(panelVisor);
        var f = new Form
        {
            Text = (_documentoAbierto != null ? Path.GetFileName(_documentoAbierto) : "Documento") + " — Editor — EscanerPro",
            Icon = Icon, StartPosition = FormStartPosition.CenterScreen, Size = new Size(1100, 900),
            WindowState = FormWindowState.Maximized, KeyPreview = true,
        };
        var aviso = new Label
        {
            Text = "El editor está en una ventana aparte. Ciérrala para volver.", Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.Gainsboro, BackColor = visor.BackColor,
        };
        padre.Controls.Add(aviso);
        padre.Controls.SetChildIndex(aviso, indice);
        f.Controls.Add(panelVisor);
        f.KeyDown += (_, e) => { if (e.Control && e.KeyCode == Keys.S) { e.Handled = true; _ = GuardarPaginas(); } };
        f.FormClosed += (_, _) =>
        {
            f.Controls.Remove(panelVisor);
            padre.Controls.Remove(aviso);
            aviso.Dispose();
            padre.Controls.Add(panelVisor);
            padre.Controls.SetChildIndex(panelVisor, indice);
            _ventanaAparte = null;
            ActualizarBarraEdicion();
            Activate();
        };
        _ventanaAparte = f;
        ActualizarBarraEdicion();
        f.Show(this);
    }

    /// <summary>Abre el PDF en el programa de PDF predeterminado de Windows (guardando antes si hay cambios).</summary>
    private async Task AbrirEnOtroPrograma()
    {
        if (_paginas.Count == 0) return;
        bool hayCambios = _sinGuardar || _documentoAbierto == null || _capas.Values.Any(c => c.Items.Count > 0);
        if (hayCambios)
        {
            var r = MessageBox.Show(this,
                "Para abrirlo en otro programa hay que guardar el documento primero.\n\n¿Guardar ahora?",
                "EscanerPro", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (r != DialogResult.OK || !await GuardarPaginas()) return;
        }
        var ruta = _documentoAbierto;
        if (ruta == null || !File.Exists(ruta)) { Estado("No se encontró el archivo guardado."); return; }
        try
        {
            Process.Start(new ProcessStartInfo(ruta) { UseShellExecute = true });
            Estado($"Abierto en otro programa: {Path.GetFileName(ruta)}. Si lo cambias allí, vuelve a abrirlo aquí para ver los cambios.");
        }
        catch (Exception ex) { Aviso("No hay un programa de PDF configurado en Windows.\n\n" + ex.Message); }
    }


    // ───────────────────────── Abrir PDF o imágenes existentes ─────────────────────────

    /// <summary>
    /// En el escritorio abre un documento cualquiera del disco. Dentro de un documento, agrega
    /// al final las páginas de otros PDF o imágenes.
    /// </summary>
    private async Task AbrirArchivo()
    {
        using var d = new OpenFileDialog
        {
            Title = "Abrir PDF o imágenes",
            Filter = "PDF e imágenes|*.pdf;*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.bmp|Todos los archivos|*.*",
            Multiselect = !_enEscritorio,
            InitialDirectory = Directory.Exists(txtCarpeta.Text) ? txtCarpeta.Text : null,
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        if (_enEscritorio) { await AbrirDocumento(d.FileName); return; }

        Ocupado(true, "Agregando páginas…");
        int antes = _paginas.Count;
        try
        {
            foreach (var archivo in d.FileNames)
                await foreach (var img in _motor.Importar(archivo))
                    AgregarPagina(img);
            Estado($"{_paginas.Count - antes} página(s) agregadas al final. Pulsa Guardar para conservarlas.");
        }
        catch (Exception ex)
        {
            Registro.Escribir("Error al abrir archivo: " + ex);
            Aviso("No se pudo abrir el archivo:\n\n" + ex.Message);
        }
        finally
        {
            Ocupado(false);
            ActualizarBotones();
        }
    }

    // ───────────────────────── Escritorio ↔ documento ─────────────────────────

    /// <summary>Abre un documento del escritorio en el editor (miniaturas + página).</summary>
    private async Task AbrirDocumento(string ruta)
    {
        if (!await CerrarDocumento()) return;
        Ocupado(true, $"Abriendo {Path.GetFileName(ruta)}…");
        ModoEscritorio(false);
        _paginaVista = 0;
        try
        {
            await foreach (var img in _motor.Importar(ruta))
                AgregarPagina(img);
            _documentoAbierto = ruta;
            _versionOriginal = _version;
            _sinGuardar = false;
            if (lista.Items.Count > 0) { lista.Items[0].Selected = true; lista.EnsureVisible(0); }
            Estado($"{Path.GetFileName(ruta)}: {_paginas.Count} página(s). Selecciona una miniatura para rotarla, moverla o eliminarla.");
        }
        catch (Exception ex)
        {
            Registro.Escribir("Error al abrir documento: " + ex);
            LimpiarTodo();
            ModoEscritorio(true);
            Aviso($"No se pudo abrir «{Path.GetFileName(ruta)}».\n\n" +
                  (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase) ? "El PDF está protegido con contraseña." : ex.Message));
        }
        finally
        {
            Ocupado(false);
            ActualizarBotones();
        }
    }

    /// <summary>
    /// Cierra el documento del editor. Si tiene cambios sin guardar, pregunta si guardarlos.
    /// Devuelve false si el usuario cancela.
    /// </summary>
    private async Task<bool> CerrarDocumento()
    {
        if (_sinGuardar && _paginas.Count > 0)
        {
            var nombre = _documentoAbierto != null ? $"«{Path.GetFileName(_documentoAbierto)}»" : "el documento escaneado";
            var r = MessageBox.Show(this, $"¿Guardar los cambios en {nombre}?", "EscanerPro", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes && !await GuardarPaginas()) return false;
        }
        LimpiarTodo();
        _documentoAbierto = null;
        _sinGuardar = false;
        return true;
    }

    private async Task VolverAlEscritorio()
    {
        var abierto = _documentoAbierto;
        if (!await CerrarDocumento()) return;
        ModoEscritorio(true);
        escritorio.Refrescar(abierto);
    }

    private void ModoEscritorio(bool si)
    {
        // Al cambiar de vista, la nueva entra deslizándose con un fundido (al editor desde la derecha,
        // de vuelta al escritorio desde la izquierda).
        if (si != _enEscritorio) Transicion.Ejecutar(_area, () => CambiarVista(si), si ? -1 : 1);
        else CambiarVista(si);
    }

    /// <summary>Carpeta de guardado elegida en «Configuración» (por defecto Documentos\Escáner Pro).</summary>
    private string CarpetaGuardado => string.IsNullOrWhiteSpace(txtCarpeta.Text) ? Ajustes.CarpetaPredeterminada : txtCarpeta.Text.Trim();

    /// <summary>Dónde guardar: la subcarpeta abierta en el escritorio si está dentro de la de guardado; si no, la de guardado.</summary>
    private string CarpetaDestino()
    {
        var raiz = Path.GetFullPath(CarpetaGuardado).TrimEnd('\\') + "\\";
        var actual = escritorio.Carpeta;
        return !string.IsNullOrEmpty(actual) && (Path.GetFullPath(actual).TrimEnd('\\') + "\\").StartsWith(raiz, StringComparison.OrdinalIgnoreCase)
            ? actual : CarpetaGuardado;
    }

    private string TextoVacio =>
        "Pulsa «Escanear» para empezar, o abre un PDF o una imagen.\n\nAl pulsar «Guardar», el documento se guarda en:\n" + txtCarpeta.Text.Trim() +
        "\n\n(Se puede cambiar en «Configuración»)";

    private void CambiarVista(bool si)
    {
        _enEscritorio = si;
        SuspendLayout();
        escritorio.Visible = si;
        panelDocumento.Visible = !si;
        foreach (var c in new Control[] { btnVolver, _soloDocumento[0], btnGuardar, btnGuardarComo, _soloDocumento[1], btnRotarIzq, btnRotarDer,
                                          btnRotar180, btnPagina, btnFiltros, _soloDocumento[2], btnDeshacer, btnEliminar })
            c.Visible = !si;
        foreach (var c in new Control[] { btnAbrirDoc, btnNuevaCarpeta, btnBorrarDoc, btnExplorador }) c.Visible = si;
        btnAbrir.Text = si ? "Abrir otro archivo…" : "Agregar páginas…";
        btnAbrir.Icono = si ? Iconos.Abrir : Iconos.Agregar;
        ResumeLayout(true);
        ActualizarBotones();
    }

    // ───────────────────────── Herramientas de página ─────────────────────────

    private void ConstruirMenuPagina()
    {
        ToolStripMenuItem Item(string texto, Func<Task> accion, Keys atajo = Keys.None)
        {
            var it = new ToolStripMenuItem(texto, null, async (_, _) => await accion());
            if (atajo != Keys.None) it.ShortcutKeys = atajo;
            return it;
        }
        var girar = new ToolStripMenuItem("Girar");
        girar.DropDownItems.Add(Item("90° a la izquierda", () => Rotar(270)));
        girar.DropDownItems.Add(Item("90° a la derecha", () => Rotar(90)));
        girar.DropDownItems.Add(Item("180°", () => Rotar(180)));
        var convertir = new ToolStripMenuItem("Convertir a");
        convertir.DropDownItems.Add(Item("Escala de grises", () => Aplicar("Convirtiendo a escala de grises", p => Task.FromResult<ProcessedImage?>(Herramientas.EscalaDeGrises(p)))));
        convertir.DropDownItems.Add(Item("Blanco y negro", () => Aplicar("Convirtiendo a blanco y negro", p => Task.FromResult<ProcessedImage?>(Herramientas.BlancoYNegro(p)))));

        menuPagina.Items.AddRange(new ToolStripItem[]
        {
            Item("Mejorar automáticamente", () => Aplicar("Mejorando", p => Task.Run<ProcessedImage?>(() => Herramientas.MejorarAutomaticamente(p)))),
            Item("Brillo, contraste y nitidez…", AjustarImagen),
            new ToolStripSeparator(),
            Item("Enderezar automáticamente", () => Aplicar("Enderezando", p => Task.Run(() => Herramientas.EnderezarAutomaticamente(p)))),
            Item("Enderezar a mano…", EnderezarAMano),
            Item("Corregir páginas al revés", () => CorregirOrientacion(lista.SelectedIndices.Cast<int>().OrderBy(i => i).ToList(), automatico: false)),
            girar,
            new ToolStripSeparator(),
            Item("Recortar…", RecortarAMano),
            Item("Recortar al contenido", () => Aplicar("Recortando márgenes", p => Task.Run(() => Herramientas.RecortarAlContenido(p)))),
            Item("Borrar bordes oscuros", () => Aplicar("Borrando bordes", p => Herramientas.BorrarBordes(_motor, p))),
            new ToolStripSeparator(),
            convertir,
            Item("Invertir colores", () => Aplicar("Invirtiendo colores", async p => await Herramientas.InvertirColores(_motor, p))),
            new ToolStripSeparator(),
            Item("Mover arriba", () => Mover(-1)),
            Item("Mover abajo", () => Mover(+1)),
            Item("Eliminar página", () => EliminarSeleccion()),
            new ToolStripSeparator(),
            Item("Deshacer", () => { Deshacer(); return Task.CompletedTask; }, Keys.Control | Keys.Z),
        });
        menuPagina.Opening += (_, e) =>
        {
            bool sel = lista.SelectedIndices.Count > 0 && !_editando && _cancelar == null && !_guardando;
            foreach (ToolStripItem it in menuPagina.Items)
                if (it is ToolStripMenuItem mi) mi.Enabled = mi.Text == "Deshacer" ? (_deshacer.Count > 0 || visor.PuedeDeshacer) && !_editando : sel;
            if (menuPagina.Items.OfType<ToolStripMenuItem>().FirstOrDefault(m => m.Text == "Mover arriba") is { } arriba)
                arriba.Enabled = sel && lista.SelectedIndices.Count == 1 && lista.SelectedIndices[0] > 0;
            if (menuPagina.Items.OfType<ToolStripMenuItem>().FirstOrDefault(m => m.Text == "Mover abajo") is { } abajo)
                abajo.Enabled = sel && lista.SelectedIndices.Count == 1 && lista.SelectedIndices[0] < _paginas.Count - 1;
        };
    }

    /// <summary>Aplica una herramienta a cada página seleccionada (se puede deshacer).</summary>
    private async Task Aplicar(string accion, Func<ProcessedImage, Task<ProcessedImage?>> herramienta)
    {
        var sel = lista.SelectedIndices.Cast<int>().OrderBy(i => i).ToList();
        if (sel.Count == 0) { Estado("Primero selecciona la(s) página(s) en las miniaturas."); return; }
        await AplanarAnotaciones();
        _editando = true;
        Ocupado(true, accion + "…");
        ActualizarBotones();
        Instantanea();
        int cambiadas = 0;
        try
        {
            foreach (int i in sel)
            {
                var nueva = await herramienta(_paginas[i]);
                if (nueva == null) continue;
                _paginas[i].Dispose();
                _paginas[i] = nueva;
                cambiadas++;
            }
        }
        catch (Exception ex)
        {
            Registro.Escribir($"Error en herramienta '{accion}': {ex}");
            Aviso("No se pudo aplicar la herramienta:\n\n" + ex.Message);
        }
        finally
        {
            _editando = false;
            Ocupado(false);
        }
        if (cambiadas == 0)
        {
            DescartarInstantanea();
            Estado("No había nada que cambiar en la(s) página(s) seleccionada(s).");
            ActualizarBotones();
            return;
        }
        _paginaVista = sel[0];
        RedibujarLista(sel.ToArray());
        Estado($"{accion}: listo en {cambiadas} página(s). Ctrl+Z para deshacer.");
    }

    private ProcessedImage? PaginaUnica()
    {
        if (lista.SelectedIndices.Count != 1) { Estado("Selecciona una sola página para esta herramienta."); return null; }
        return _paginas[lista.SelectedIndices[0]];
    }

    private async Task RecortarAMano()
    {
        var p = PaginaUnica();
        if (p == null) return;
        using var img = Herramientas.Vista(p, 1400);
        using var d = new DialogoRecorte(img);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var area = d.Seleccion;
        await Aplicar("Recortando", x => Task.FromResult<ProcessedImage?>(Herramientas.Recortar(x, area)));
    }

    private async Task EnderezarAMano()
    {
        var p = PaginaUnica();
        if (p == null) return;
        using var baseImg = Herramientas.Vista(p, 900);
        var sugerido = await Task.Run(() => Herramientas.AnguloTorcido(p)) ?? 0;
        using var d = new DialogoAjuste("Enderezar página",
            new[] { ("Ángulo", -150, 150, (Func<int, string>)(v => $"{v / 10.0:+0.0;-0.0;0}°")) },
            dlg => Herramientas.GirarVista(baseImg, dlg.Valor1 / 10.0));
        // Arranca con el ángulo que sugiere el detector automático; el usuario lo afina.
        if (Math.Abs(sugerido) >= 0.1) d.Establecer(0, (int)Math.Round(-sugerido * 10));
        if (d.ShowDialog(this) != DialogResult.OK || d.Valor1 == 0) return;
        double grados = d.Valor1 / 10.0;
        await Aplicar("Enderezando", x => Task.FromResult<ProcessedImage?>(Herramientas.Girar(x, grados)));
    }

    private async Task AjustarImagen()
    {
        var p = PaginaUnica() ?? (lista.SelectedIndices.Count > 1 ? _paginas[lista.SelectedIndices[0]] : null);
        if (p == null) return;
        Func<int, string> num = v => v.ToString("+0;-0;0");
        using var d = new DialogoAjuste("Brillo, contraste y nitidez",
            new[] { ("Brillo", -100, 100, num), ("Contraste", -100, 100, num), ("Nitidez", 0, 100, num) },
            dlg =>
            {
                var extra = new List<NAPS2.Images.Transforms.Transform>();
                if (dlg.Valor1 != 0) extra.Add(new BrightnessTransform(dlg.Valor1 * 10));
                if (dlg.Valor2 != 0) extra.Add(new TrueContrastTransform(dlg.Valor2 * 10));
                if (dlg.Valor3 != 0) extra.Add(new SharpenTransform(dlg.Valor3 * 10));
                return Herramientas.Vista(p, 900, extra.ToArray());
            });
        if (d.ShowDialog(this) != DialogResult.OK) return;
        int b = d.Valor1 * 10, c = d.Valor2 * 10, n = d.Valor3 * 10;
        if (b == 0 && c == 0 && n == 0) return;
        await Aplicar("Ajustando imagen", x => Task.FromResult<ProcessedImage?>(Herramientas.Ajustar(x, b, c, n)));
    }

    // ───────────────────────── Actualizaciones (GitHub) ─────────────────────────

    /// <summary>Al abrir: si en GitHub hay una versión más nueva, se ofrece instalarla.</summary>
    private async Task BuscarActualizacion(bool manual = false)
    {
        Actualizador.Novedad? n;
        if (manual) Estado("Buscando actualizaciones…");
        try { n = await Actualizador.Buscar(); }
        catch (Exception ex)
        {
            Registro.Escribir("Buscar actualización: " + ex.Message);   // sin internet: al abrir, nada
            if (manual) Aviso("No se pudo consultar GitHub. Revisa la conexión a internet.\n\n" + ex.Message);
            return;
        }
        if (manual && n == null) { Estado("Ya tienes la última versión."); Notificar("Sin actualizaciones", $"Tienes la última versión ({Actualizador.VersionActual}).", TipoAviso.Exito); return; }
        if (n == null || (!manual && n.Numero.ToString() == _aj.VersionOmitida) || IsDisposed) return;
        Registro.Escribir($"Hay una versión nueva: {n.Numero} (instalada {Actualizador.VersionActual}).");
        Notificar($"Nueva versión {n.Numero} disponible", "EscanerPro se puede actualizar.", TipoAviso.Info);
        var notas = n.Notas.Length > 600 ? n.Notas[..600] + "…" : n.Notas;
        var r = MessageBox.Show(this,
            $"Hay una versión nueva de EscanerPro: {n.Numero} (tienes la {Actualizador.VersionActual}).\n\n" +
            (notas.Length > 0 ? "Novedades:\n" + notas + "\n\n" : "") +
            "¿Descargarla e instalarla ahora? EscanerPro se cerrará y volverá a abrirse solo.\n\n" +
            "Sí = actualizar ahora · No = después · Cancelar = no volver a avisar de esta versión",
            "Actualización disponible", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
        if (r == DialogResult.Cancel) { _aj.VersionOmitida = n.Numero.ToString(); return; }
        if (r != DialogResult.Yes) return;

        string instalador;
        Ocupado(true, $"Descargando la versión {n.Numero}…");
        try
        {
            var progreso = new Progress<int>(p => Estado($"Descargando la versión {n.Numero}… {p} %"));
            instalador = await Actualizador.Descargar(n, progreso, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Registro.Escribir("Descargar actualización: " + ex);
            Aviso("No se pudo descargar la actualización:\n\n" + ex.Message + "\n\nPuedes descargarla a mano desde:\n" + Actualizador.PaginaVersiones);
            return;
        }
        finally { Ocupado(false); }

        try
        {
            // El instalador espera a que EscanerPro se cierre, actualiza y lo vuelve a abrir.
            Process.Start(new ProcessStartInfo(instalador, "/actualizar") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Aviso("No se pudo iniciar el instalador:\n\n" + ex.Message);
            return;
        }
        Close();   // si hay un documento sin guardar, AlCerrar pregunta como siempre
    }

    // ───────────────────────── Driver de impresión Ricoh (V4 → v3) ─────────────────────────

    /// <summary>
    /// Si alguna impresora usa el driver V4 de Ricoh (imprime 1 sola copia aunque se pidan varias), ofrece
    /// cambiarla al driver clásico oficial «RICOH M 320F PCL 6».
    /// </summary>
    private async Task RevisarDriverImpresion(bool manual = false)
    {
        var conV4 = DriverImpresion.ImpresorasConV4();
        if (conV4.Count == 0)
        {
            if (manual) Notificar("Driver de impresión", "No hay impresoras con el driver V4.", TipoAviso.Exito);
            return;
        }
        if (_aj.DriverV4Omitido && !manual) return;
        Registro.Escribir("Impresoras con driver V4: " + string.Join(", ", conV4));
        var r = MessageBox.Show(this,
            $"Estas impresoras usan el driver «{DriverImpresion.DriverV4}», que imprime UNA sola copia aunque pidas varias:\n\n" +
            string.Join("\n", conV4.Select(n => "   • " + n)) +
            $"\n\n¿Cambiarlas ahora al driver oficial «{DriverImpresion.DriverNuevo}»?\n" +
            "Se descarga de la página de Ricoh (21 MB) y Windows pedirá permiso de administrador. Mientras tanto no imprimas.\n\n" +
            "Sí = cambiar ahora · No = después · Cancelar = no volver a preguntar",
            "Actualizar driver de impresión", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
        if (r == DialogResult.Cancel) { _aj.DriverV4Omitido = true; _aj.Guardar(); return; }
        if (r != DialogResult.Yes) return;

        Ocupado(true, "Actualizando el driver de impresión…");
        try
        {
            var (ok, mensaje) = await DriverImpresion.Actualizar(new Progress<string>(Estado), CancellationToken.None);
            Estado(mensaje.Split('\n')[0]);
            if (ok) Notificar("Driver de impresión", "Actualizado: ya imprime varias copias.", TipoAviso.Exito);
            MessageBox.Show(this, mensaje, "Driver de impresión", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            Registro.Escribir("Actualizar driver: " + ex);
            Aviso("No se pudo actualizar el driver de impresión:\n\n" + ex.Message);
        }
        finally { Ocupado(false); }
    }

    // ───────────────────────── Filtros prestablecidos ─────────────────────────

    /// <summary>Panel con una miniatura de la página por cada filtro; clic = aplicarlo.</summary>
    private void MostrarFiltros()
    {
        if (_paginas.Count == 0) return;
        var sel = lista.SelectedIndices.Cast<int>().OrderBy(i => i).ToList();
        if (sel.Count == 0) sel = new() { Math.Clamp(_paginaVista, 0, _paginas.Count - 1) };
        var muestra = _paginas[sel[0]];
        var actual = _filtradas.TryGetValue(muestra, out var info) ? info.Filtro : FiltroDoc.Original;
        var fuente = (info.Original ?? muestra).Clone();

        var menu = new ToolStripDropDown { Padding = new Padding(8), DropShadowEnabled = true, BackColor = Tema.Superficie };
        var contenedor = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, BackColor = Tema.Superficie, Padding = new Padding(4) };
        contenedor.Controls.Add(new Label
        {
            Text = sel.Count > 1 ? $"Filtro para {sel.Count} páginas seleccionadas" : $"Filtro para la página {sel[0] + 1}",
            AutoSize = true, Font = Tema.Semibold, ForeColor = Tema.Texto, Margin = new Padding(4, 2, 4, 8),
        });
        var fila = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Tema.Superficie, Margin = Padding.Empty };
        var chkTodas = new CasillaModerna { Text = $"Aplicar a todas las páginas ({_paginas.Count})", AutoSize = true, Margin = new Padding(4, 8, 4, 2) };
        var cajas = new List<(FiltroDoc, PictureBox)>();
        foreach (var (filtro, nombre, ayudaTexto) in Filtros.Todos)
        {
            bool elegido = filtro == actual;
            var tarjeta = new TableLayoutPanel
            {
                AutoSize = true, ColumnCount = 1, Margin = new Padding(4), Padding = new Padding(4), Cursor = Cursors.Hand,
                BackColor = elegido ? Tema.AcentoSuave : Tema.Superficie,
            };
            var foto = new PictureBox { Size = new Size(104, 136), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(236, 239, 243), Margin = new Padding(0), Cursor = Cursors.Hand };
            var rotulo = new Label
            {
                Text = nombre, AutoSize = false, Width = 104, Height = 22, TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand,
                Font = elegido ? Tema.Semibold : Tema.Normal, ForeColor = elegido ? Tema.AcentoTexto : Tema.Texto, Margin = new Padding(0, 4, 0, 0),
            };
            tarjeta.Controls.Add(foto);
            tarjeta.Controls.Add(rotulo);
            void Elegir(object? _, EventArgs __)
            {
                menu.Close();
                var indices = chkTodas.Checked ? Enumerable.Range(0, _paginas.Count).ToList() : sel;
                _ = AplicarFiltro(indices, filtro);
            }
            foreach (Control c in new Control[] { tarjeta, foto, rotulo })
            {
                c.Click += Elegir;
                ayuda.SetToolTip(c, ayudaTexto);
            }
            tarjeta.MouseEnter += (_, _) => { if (!elegido) tarjeta.BackColor = Tema.FondoPanel; };
            tarjeta.MouseLeave += (_, _) => { if (!elegido && !tarjeta.ClientRectangle.Contains(tarjeta.PointToClient(Cursor.Position))) tarjeta.BackColor = Tema.Superficie; };
            fila.Controls.Add(tarjeta);
            cajas.Add((filtro, foto));
        }
        contenedor.Controls.Add(fila);
        if (_paginas.Count > 1) contenedor.Controls.Add(chkTodas);
        var host = new ToolStripControlHost(contenedor) { AutoSize = true, Margin = Padding.Empty, Padding = Padding.Empty };
        menu.Items.Add(host);
        menu.Closed += (_, _) => { foreach (var (_, f) in cajas) f.Image?.Dispose(); };
        menu.Show(btnFiltros, new Point(0, btnFiltros.Height));

        // Miniaturas: se calculan en segundo plano sobre una vista pequeña de la página original.
        _ = Task.Run(() =>
        {
            using var _f = fuente;
            using var chica = Herramientas.Vista(fuente, 300);
            foreach (var (filtro, foto) in cajas)
            {
                var img = Filtros.Aplicar(chica, filtro);
                try { foto.BeginInvoke(() => { if (foto.IsDisposed) img.Dispose(); else foto.Image = img; }); }
                catch { img.Dispose(); return; }
            }
        });
    }

    /// <summary>Aplica el filtro a esas páginas partiendo siempre de su imagen original (no se acumulan). Ctrl+Z deshace.</summary>
    private async Task AplicarFiltro(List<int> indices, FiltroDoc filtro)
    {
        indices = indices.Where(i => i >= 0 && i < _paginas.Count).ToList();
        if (indices.Count == 0) return;
        await AplanarAnotaciones();
        _editando = true;
        Ocupado(true, $"Aplicando el filtro «{Filtros.NombreDe(filtro)}» ({indices.Count} página(s))…");
        ActualizarBotones();
        Instantanea();
        int hechas = 0;
        try
        {
            using var turnos = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount / 2));
            var trabajos = indices.Select(async i =>
            {
                var pagina = _paginas[i];
                var (original, _) = _filtradas.TryGetValue(pagina, out var inf) ? inf : (pagina, FiltroDoc.Original);
                await turnos.WaitAsync();
                try
                {
                    var nueva = filtro == FiltroDoc.Original ? original.Clone() : await Herramientas.AplicarFiltro(_motor, original, filtro);
                    return (i, pagina, original, nueva);
                }
                finally { turnos.Release(); }
            }).ToList();
            foreach (var (i, pagina, original, nueva) in await Task.WhenAll(trabajos))
            {
                bool eraFiltrada = _filtradas.Remove(pagina);
                if (filtro != FiltroDoc.Original)
                    _filtradas[nueva] = (eraFiltrada ? original : original.Clone(), filtro);
                else if (eraFiltrada) original.Dispose();
                _paginas[i] = nueva;
                pagina.Dispose();
                hechas++;
            }
        }
        catch (Exception ex)
        {
            Registro.Escribir("Error al aplicar filtro: " + ex);
            Aviso("No se pudo aplicar el filtro:\n\n" + ex.Message);
        }
        finally
        {
            _editando = false;
            Ocupado(false);
        }
        if (hechas == 0) { DescartarInstantanea(); ActualizarBotones(); return; }
        _paginaVista = indices[0];
        RedibujarLista(lista.SelectedIndices.Cast<int>().ToArray());
        Estado($"Filtro «{Filtros.NombreDe(filtro)}» aplicado a {hechas} página(s). Ctrl+Z para deshacer.");
    }

    // ───────────────────────── Deshacer ─────────────────────────

    /// <summary>Guarda el estado actual de las páginas para poder deshacer el próximo cambio.</summary>
    private void Instantanea()
    {
        _deshacer.Add(_paginas.Select(p => p.Clone()).ToList());
        if (_deshacer.Count > 20) { foreach (var p in _deshacer[0]) p.Dispose(); _deshacer.RemoveAt(0); }
    }

    private void DescartarInstantanea()
    {
        if (_deshacer.Count == 0) return;
        foreach (var p in _deshacer[^1]) p.Dispose();
        _deshacer.RemoveAt(_deshacer.Count - 1);
    }

    private void Deshacer()
    {
        if (!_enEscritorio && visor.PuedeDeshacer) { visor.Deshacer(); Estado("Cambio en la página deshecho."); return; }
        if (_deshacer.Count == 0 || _editando || _cancelar != null || _guardando) return;
        var anterior = _deshacer[^1];
        _deshacer.RemoveAt(_deshacer.Count - 1);
        var sel = lista.SelectedIndices.Cast<int>().Where(i => i < anterior.Count).ToArray();
        foreach (var p in _paginas) p.Dispose();
        _paginas.Clear();
        _paginas.AddRange(anterior);
        RedibujarLista(sel);
        Estado("Cambio deshecho.");
    }

    private void VaciarDeshacer()
    {
        foreach (var lista_ in _deshacer) foreach (var p in lista_) p.Dispose();
        _deshacer.Clear();
    }

    // ───────────────────────── Eventos ─────────────────────────

    private void ConectarEventos()
    {
        btnBuscar.Click += async (_, _) => await BuscarDispositivos();
        btnAbrir.Click += async (_, _) => await AbrirArchivo();
        btnVolver.Click += async (_, _) => await VolverAlEscritorio();
        ConstruirMenuPagina();
        lista.ContextMenuStrip = menuPagina;
        btnPagina.Click += (_, _) => menuPagina.Show(btnPagina, new Point(0, btnPagina.Height));
        btnFiltros.Click += (_, _) => MostrarFiltros();
        btnDeshacer.Click += (_, _) => Deshacer();
        ConectarEditor();
        btnGuardarComo.Click += async (_, _) => await GuardarPaginas(comoNuevo: true);
        btnAbrirDoc.Click += (_, _) => escritorio.AbrirSeleccionado();
        btnNuevaCarpeta.Click += (_, _) => escritorio.NuevaCarpeta();
        btnBorrarDoc.Click += (_, _) => escritorio.Eliminar();
        btnExplorador.Click += (_, _) => escritorio.MostrarEnExplorador();
        escritorio.AbrirDocumento += async ruta => await AbrirDocumento(ruta);
        escritorio.SeleccionCambiada += ActualizarBotones;
        escritorio.Mensaje += Estado;
        escritorio.RenombradoArchivo += (viejo, nuevo) =>
        {
            if (string.Equals(_documentoAbierto, viejo, StringComparison.OrdinalIgnoreCase)) _documentoAbierto = nuevo;
        };
        btnRotar180.Click += async (_, _) => await Rotar(180);
        _temporizadorVista.Tick += async (_, _) => { _temporizadorVista.Stop(); await RefrescarVista(); };
        lista.MouseClick += (_, _) => { if (lista.SelectedIndices.Count == 1) IrAPagina(lista.SelectedIndices[0]); };
        lista.KeyUp += (_, e) => { if (e.KeyCode is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Home or Keys.End && lista.SelectedIndices.Count == 1) IrAPagina(lista.SelectedIndices[0]); };
        visor.CambiarPagina += d =>
        {
            int i = Math.Clamp(_paginaVista + d, 0, Math.Max(_paginas.Count - 1, 0));
            if (i == _paginaVista || _paginas.Count == 0) return;
            lista.SelectedIndices.Clear();
            lista.Items[i].Selected = true;
            lista.EnsureVisible(i);
            IrAPagina(i);
        };
        chkOcr.CheckedChanged += (_, _) => PedirVista();
        cmbIdioma.SelectedIndexChanged += (_, _) => PedirVista();
        cmbDriver.SelectedIndexChanged += async (_, _) => { if (Visible) await BuscarDispositivos(); };
        btnEscanear.Click += async (_, _) => await EscanearOCancelar();
        btnGuardar.Click += async (_, _) => await GuardarPaginas();
        btnRotarIzq.Click += async (_, _) => await Rotar(270);
        btnRotarDer.Click += async (_, _) => await Rotar(90);
        btnSubir.Click += async (_, _) => await Mover(-1);
        btnBajar.Click += async (_, _) => await Mover(+1);
        btnEliminar.Click += async (_, _) => await EliminarSeleccion();
        btnLimpiar.Click += (_, _) =>
        {
            if (_paginas.Count > 0 && Confirmar("¿Quitar todas las páginas escaneadas?")) LimpiarTodo();
        };
        lista.SelectedIndexChanged += (_, _) => ActualizarBotones();
        lista.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) _ = EliminarSeleccion();
            else if (e.Control && e.KeyCode == Keys.Z) Deshacer();
            else if (e.Control && e.KeyCode == Keys.A) foreach (ListViewItem it in lista.Items) it.Selected = true;
        };
        trkCalidad.ValueChanged += (_, _) => lblCalidad.Text = trkCalidad.Value + "%";
        trkBrillo.ValueChanged += (_, _) => lblBrillo.Text = trkBrillo.Value.ToString("+0;-0;0");
        trkContraste.ValueChanged += (_, _) => lblContraste.Text = trkContraste.Value.ToString("+0;-0;0");
        cmbFormato.SelectedIndexChanged += (_, _) => ActualizarDependencias();
        cmbSeparar.SelectedIndexChanged += (_, _) => ActualizarDependencias();
        chkOcr.CheckedChanged += (_, _) => ActualizarDependencias();
        btnCarpeta.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { SelectedPath = txtCarpeta.Text, Description = "Carpeta donde guardar los escaneos" };
            if (d.ShowDialog(this) == DialogResult.OK)
            {
                txtCarpeta.Text = d.SelectedPath;
            }
        };
        txtCarpeta.TextChanged += (_, _) => lblCarpeta.Text = txtCarpeta.Text;
        lblCarpeta.Text = txtCarpeta.Text;
        btnConfiguracion.Click += async (_, _) => await AbrirConfiguracion();
        FormClosing += AlCerrar;
    }

    /// <summary>Ventana «Configuración»: carpeta de guardado y actualizaciones.</summary>
    private async Task AbrirConfiguracion()
    {
        using var f = new VentanaConfiguracion(txtCarpeta.Text.Trim());
        if (f.ShowDialog(this) != DialogResult.OK) return;
        if (!string.IsNullOrWhiteSpace(f.Carpeta) && f.Carpeta != txtCarpeta.Text)
        {
            txtCarpeta.Text = f.Carpeta;
            _aj.Carpeta = f.Carpeta;
            _aj.Guardar();
            escritorio.Iniciar(f.Carpeta);
            Notificar("Carpeta de guardado", f.Carpeta, TipoAviso.Exito);
        }
        if (f.BuscarActualizacionPedido) await BuscarActualizacion(manual: true);
        if (f.DriverPedido) await RevisarDriverImpresion(manual: true);
    }

    /// <summary>Activa o desactiva opciones según las demás.</summary>
    private void ActualizarDependencias()
    {
        var formato = (FormatoSalida)Math.Max(cmbFormato.SelectedIndex, 0);
        bool esPdf = formato is FormatoSalida.PdfUnico or FormatoSalida.PdfPorPagina;
        trkCalidad.Enabled = lblCalidad.Enabled = formato == FormatoSalida.Jpg;
        chkOcr.Enabled = esPdf;
        cmbIdioma.Enabled = esPdf && chkOcr.Checked;
        chkPdfA.Enabled = txtContrasena.Enabled = esPdf;
        // Si la hoja en blanco es el separador, no se pueden quitar las hojas en blanco al escanear.
        bool separaPorBlanco = cmbSeparar.SelectedIndex == (int)Separacion.HojaEnBlanco;
        chkBlanco.Enabled = !separaPorBlanco;
        ayuda.SetToolTip(chkBlanco, separaPorBlanco ? "No disponible: las hojas en blanco se usan para separar documentos." : "Descarta las páginas sin contenido (por ejemplo, reversos en blanco al escanear en dúplex).");
    }

    private async Task BuscarDispositivos()
    {
        btnBuscar.Enabled = false;
        cmbDispositivo.Items.Clear();
        cmbDispositivo.Items.Add("Buscando…");
        cmbDispositivo.SelectedIndex = 0;
        Ocupado(true, "Buscando escáneres…");
        try
        {
            _dispositivos = await _motor.BuscarDispositivos(DriverElegido());
            cmbDispositivo.Items.Clear();
            foreach (var d in _dispositivos) cmbDispositivo.Items.Add(d.Name);
            if (_dispositivos.Count == 0)
            {
                cmbDispositivo.Items.Add("(no se encontraron escáneres)");
                cmbDispositivo.SelectedIndex = 0;
                Estado("No se encontró ningún escáner con este tipo de driver.");
                return;
            }
            // Preferencia: el último usado; si no, la Ricoh M 320; si no, el primero.
            int i = _dispositivos.FindIndex(d => d.ID == _aj.DispositivoId);
            if (i < 0) i = _dispositivos.FindIndex(d => d.Name.Contains("M 320", StringComparison.OrdinalIgnoreCase));
            cmbDispositivo.SelectedIndex = Math.Max(i, 0);
            Estado($"{_dispositivos.Count} escáner(es) encontrado(s).");
        }
        catch (Exception ex)
        {
            cmbDispositivo.Items.Clear();
            Estado("Error al buscar escáneres: " + ex.Message);
        }
        finally
        {
            btnBuscar.Enabled = true;
            Ocupado(false);
            ActualizarBotones();
        }
    }

    /// <summary>
    /// La impresora escanea por WSD (sin drivers), pero Windows aún no la agregó: se abre el asistente
    /// de Windows para agregarla. Luego basta con «Buscar» para que aparezca lista para escanear.
    /// </summary>
    private async Task AgregarEscanerAWindows(ScanDevice disp)
    {
        var nombre = disp.Name.Replace(" · agregar a Windows", "");
        int p = nombre.LastIndexOf(" (", StringComparison.Ordinal);
        var modelo = p > 0 ? nombre[..p] : nombre;
        if (MessageBox.Show(this,
                $"«{nombre}» puede escanear sin instalar drivers, pero primero hay que agregarla a Windows (solo esta vez).\n\n¿Agregarla ahora?",
                "Agregar escáner", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Ocupado(true, $"Agregando {modelo} a Windows…");
        string? error;
        try { error = await Motor.AgregarWsdAWindows(modelo); }
        catch (Exception ex) { error = ex.Message; Registro.Escribir("Agregar WSD: " + ex); }
        finally { Ocupado(false); }
        if (error == null)
        {
            Estado($"{modelo} quedó agregada. Buscando escáneres…");
            _aj.DispositivoId = "";
            await Task.Delay(3000);   // Windows tarda un momento en publicar el escáner
            await BuscarDispositivos();
            int k = _dispositivos.FindIndex(d => d.Driver == Driver.Wia && d.Name.Contains(modelo.Contains(' ') ? modelo[(modelo.IndexOf(' ') + 1)..] : modelo, StringComparison.OrdinalIgnoreCase));
            if (k >= 0) cmbDispositivo.SelectedIndex = k;
            Notificar("Escáner listo", modelo + " ya se puede usar.", TipoAviso.Exito);
            return;
        }
        // Plan B: el asistente de Windows.
        if (MessageBox.Show(this, $"No se pudo agregar automáticamente ({error})\n\n¿Abrir el asistente de Windows «Agregar un dispositivo»? Elige la impresora y, al terminar, pulsa «Buscar».",
                "Agregar escáner", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
        try
        {
            var asistente = Path.Combine(Environment.SystemDirectory, "DevicePairingWizard.exe");
            Process.Start(new ProcessStartInfo(File.Exists(asistente) ? asistente : "ms-settings:printers") { UseShellExecute = true });
        }
        catch { try { Process.Start(new ProcessStartInfo("ms-settings:printers") { UseShellExecute = true }); } catch { } }
    }

    private async Task EscanearOCancelar()
    {
        if (_cancelar != null) { _cancelar.Cancel(); Estado("Cancelando…"); return; }

        var disp = DispositivoElegido();
        if (disp == null) { Aviso("Primero elige un escáner (botón Buscar)."); return; }
        if (disp.ID.StartsWith(Motor.PrefijoSinAgregar, StringComparison.Ordinal)) { await AgregarEscanerAWindows(disp); return; }

        var separar = (Separacion)cmbSeparar.SelectedIndex;
        var ajustes = new AjustesEscaneo
        {
            Driver = disp.Driver,
            Dispositivo = disp,
            Origen = cmbOrigen.SelectedIndex switch { 0 => PaperSource.Flatbed, 2 => PaperSource.Duplex, _ => PaperSource.Feeder },
            Color = cmbColor.SelectedIndex switch { 1 => BitDepth.Grayscale, 2 => BitDepth.BlackAndWhite, _ => BitDepth.Color },
            Dpi = int.Parse((string)cmbDpi.SelectedItem!),
            Tamano = cmbTamano.SelectedIndex switch { 1 => PageSize.Legal, 2 => PageSize.A4, _ => PageSize.Letter },
            Brillo = trkBrillo.Value * 10,
            Contraste = trkContraste.Value * 10,
            MostrarInterfazDriver = chkDriver.Checked,
            QuitarEnBlanco = chkBlanco.Checked && separar != Separacion.HojaEnBlanco,
            Enderezar = chkEnderezar.Checked,
            RecortarBordes = chkRecortar.Checked,
            DetectarCodigos = separar == Separacion.CodigoDeBarras,
        };

        // Dúplex: el driver TWAIN de Ricoh ignora la orden de escanear a dos caras (solo la respeta
        // desde su propia ventana). La impresora sí lo hace por red (eSCL), así que se usa esa vía.
        if (ajustes.Origen == PaperSource.Duplex && ajustes.Driver == Driver.Twain && !ajustes.MostrarInterfazDriver)
        {
            Estado("Dúplex: buscando la conexión de red del escáner…");
            var red = await _motor.BuscarEquivalenteEscl(disp);
            if (red != null)
            {
                ajustes.Driver = Driver.Escl;
                ajustes.Dispositivo = red;
                Registro.Escribir($"Dúplex: TWAIN '{disp.Name}' → eSCL '{red.Name}'");
            }
            else Registro.Escribir($"Dúplex: no se encontró equivalente eSCL para '{disp.Name}'; se usa TWAIN.");
        }

        // Desde el escritorio, escanear crea un documento nuevo; dentro de un documento, agrega páginas al final.
        bool desdeEscritorio = _enEscritorio;
        if (desdeEscritorio) { _documentoAbierto = null; _paginaVista = 0; ModoEscritorio(false); }
        else if (_paginas.Count > 0) _paginaVista = _paginas.Count;

        _cancelar = new CancellationTokenSource();
        btnEscanear.Text = "Cancelar";
        Ocupado(true, ajustes.Driver == Driver.Escl && DriverElegido() == Driver.Twain
            ? $"Escaneando a dos caras por red ({ajustes.Dispositivo!.Name})…" : "Escaneando…");
        ActualizarBotones();
        visor.IniciarEfecto(EfectoVisor.Escaneo);
        int nuevas = 0;
        const int intentos = 3;
        try
        {
            // El escáner a veces no responde justo después de un escaneo anterior (sigue ocupado
            // cerrando la sesión, o el sensor del alimentador aún no se actualizó). En vez de mostrar
            // un error, se reintenta solo unas veces mientras no haya llegado ninguna página.
            bool esperarHojas = ajustes.Driver == Driver.Escl && ajustes.Origen != PaperSource.Flatbed;
            bool yaSeEspero = false;
            for (int intento = 1; ; intento++)
            {
                try
                {
                    // La impresora tarda en notar las hojas recién puestas: se espera a que las vea
                    // (en vez de reintentar a ciegas, que fallaba las 3 veces seguidas).
                    if (esperarHojas && !await _motor.EsperarHojasEscl(ajustes.Dispositivo!, TimeSpan.FromSeconds(30),
                            s => Estado($"Despertando la impresora para que detecte las hojas… ({s} s). Si no reacciona, toca cualquier botón de la impresora."),
                            _cancelar.Token))
                    { yaSeEspero = true; throw new DeviceFeederEmptyException(); }
                    await foreach (var img in _motor.Escanear(ajustes, Handle, _cancelar.Token))
                    {
                        AgregarPagina(img);
                        nuevas++;
                        Estado($"Escaneando… {nuevas} página(s)");
                    }
                    bool alimentador = ajustes.Origen != PaperSource.Flatbed;
                    if (nuevas == 0 && alimentador && intento < intentos)
                    {
                        Registro.Escribir($"Escaneo sin páginas (intento {intento}); reintentando.");
                        Estado($"El escáner no entregó páginas; reintentando ({intento + 1}/{intentos})…");
                        await Task.Delay(2000, _cancelar.Token);
                        continue;
                    }
                    break;
                }
                catch (NoFeederSupportException) when (nuevas == 0 && ajustes.Origen != PaperSource.Flatbed && intento < intentos)
                {
                    // Escáner solo de vidrio (p. ej. Epson L355): se cambia el origen y se escanea desde el vidrio.
                    Registro.Escribir($"'{disp.Name}' no tiene alimentador: se usa el vidrio.");
                    ajustes.Origen = PaperSource.Flatbed;
                    esperarHojas = false;
                    cmbOrigen.SelectedIndex = 0;
                    Estado("Este escáner no tiene alimentador: escaneando desde el vidrio…");
                    Notificar("Escaneando desde el vidrio", "Este escáner no tiene alimentador; se cambió el origen a «Vidrio».", TipoAviso.Info);
                }
                catch (Exception ex) when (nuevas == 0 && intento < intentos && Errores.EsReintentable(ex) && !_cancelar.IsCancellationRequested
                                           && !yaSeEspero)
                {
                    // (Si fue la propia espera la que se rindió tras 30 s, no se reintenta: ya se esperó.)
                    Registro.Escribir($"Error de escaneo (intento {intento}), se reintenta: {ex.GetType().Name}: {ex.Message}");
                    Estado($"El escáner no respondió; reintentando ({intento + 1}/{intentos})…");
                    await Task.Delay(ex is DeviceFeederEmptyException ? 1000 : 3000, _cancelar.Token);
                }
            }
            Estado(nuevas == 0
                ? "No se escaneó ninguna página. ¿Hay papel en el alimentador?"
                : $"{nuevas} página(s) escaneada(s). Total: {_paginas.Count}.");
            if (nuevas == 0) Notificar("No se escaneó ninguna página", "¿Hay papel en el alimentador?", TipoAviso.Advertencia);
            else Notificar("Escaneo terminado", $"{nuevas} página(s) nuevas · {_paginas.Count} en total", TipoAviso.Exito);
        }
        catch (OperationCanceledException)
        {
            Estado($"Escaneo cancelado. {nuevas} página(s) recibidas.");
            Notificar("Escaneo cancelado", $"{nuevas} página(s) recibidas", TipoAviso.Info);
        }
        catch (Exception ex)
        {
            Registro.Escribir($"Error de escaneo (definitivo): {ex}");
            Estado("Error al escanear.");
            Aviso(Errores.Explicar(ex));
        }
        finally
        {
            visor.DetenerEfecto();
            _cancelar.Dispose();
            _cancelar = null;
            btnEscanear.Text = "Escanear";
            Ocupado(false);
            if (desdeEscritorio && _paginas.Count == 0) ModoEscritorio(true);
            ActualizarBotones();
        }
        // Algunas impresoras entregan las hojas al revés según cómo entren al alimentador
        // (sobre todo en dúplex). Se revisan las páginas nuevas y se enderezan las que vengan al revés.
        if (nuevas > 0 && chkOrientacion.Checked && _paginas.Count >= nuevas)
            await CorregirOrientacion(Enumerable.Range(_paginas.Count - nuevas, nuevas).ToList(), automatico: true);
        // Filtro elegido para los escaneos (como en las apps del teléfono): se aplica a las hojas nuevas.
        if (nuevas > 0 && cmbFiltroEscaneo.SelectedIndex > 0 && _paginas.Count >= nuevas)
            await AplicarFiltro(Enumerable.Range(_paginas.Count - nuevas, nuevas).ToList(), Filtros.Todos[cmbFiltroEscaneo.SelectedIndex].Filtro);
    }

    /// <summary>Detecta con el OCR las páginas que están al revés (180°) y las endereza. Se puede deshacer.</summary>
    private async Task CorregirOrientacion(List<int> indices, bool automatico)
    {
        if (indices.Count == 0) return;
        var idioma = CodigosIdioma[Math.Max(cmbIdioma.SelectedIndex, 0)];
        _editando = true;
        Ocupado(true, $"Revisando si hay páginas al revés ({indices.Count})…");
        ActualizarBotones();
        var copias = indices.Select(i => _paginas[i].Clone()).ToList();
        int corregidas = 0;
        try
        {
            using var turnos = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount / 2));
            var resultados = await Task.WhenAll(copias.Select(async c =>
            {
                await turnos.WaitAsync();
                try { return await Task.Run(() => Herramientas.EstaAlReves(c, idioma)); }
                catch (Exception ex) { Registro.Escribir("Error revisando orientación: " + ex); return null; }
                finally { turnos.Release(); }
            }));
            if (resultados.Any(r => r == true))
            {
                Instantanea();
                for (int k = 0; k < indices.Count; k++)
                {
                    if (resultados[k] != true) continue;
                    int i = indices[k];
                    _paginas[i] = _paginas[i].WithTransform(new RotationTransform(180), true);
                    corregidas++;
                }
            }
        }
        finally
        {
            foreach (var c in copias) c.Dispose();
            _editando = false;
            Ocupado(false);
        }
        if (corregidas > 0)
        {
            _paginaVista = indices[0];
            RedibujarLista();
            Estado($"{corregidas} página(s) venían al revés y se enderezaron solas. Si no querías eso: Ctrl+Z.");
            Notificar($"{corregidas} página(s) enderezadas", "Venían al revés. Ctrl+Z para deshacer.", TipoAviso.Info);
            Registro.Escribir($"Orientación: {corregidas} de {indices.Count} página(s) giradas 180°.");
        }
        else
        {
            ActualizarBotones();
            Estado(automatico ? $"{_paginas.Count} página(s). Todas las páginas están derechas."
                              : "No se encontraron páginas al revés (las hojas sin texto no se pueden revisar).");
        }
    }

    /// <summary>
    /// Guarda el documento completo, tal como se ve en la vista previa. Si es un PDF abierto desde el
    /// escritorio, lo reemplaza (con las rotaciones y cambios aplicados); si es un escaneo nuevo o se
    /// pide «como nuevo», crea archivo(s) nuevos en la carpeta actual. Devuelve true si se guardó.
    /// </summary>
    private async Task<bool> GuardarPaginas(bool comoNuevo = false)
    {
        if (_paginas.Count == 0) return false;
        await AplanarAnotaciones();
        var paginas = _paginas.ToList();
        bool reemplazar = !comoNuevo && _documentoAbierto != null
            && Path.GetExtension(_documentoAbierto).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

        var g = new AjustesGuardado
        {
            Formato = (FormatoSalida)cmbFormato.SelectedIndex,
            Carpeta = CarpetaDestino(),
            NombreBase = Ajustes.ExpandirNombre(txtNombre.Text),
            CalidadJpg = trkCalidad.Value,
            Separar = (Separacion)cmbSeparar.SelectedIndex,
            Ocr = chkOcr.Enabled && chkOcr.Checked,
            IdiomaOcr = CodigosIdioma[Math.Max(cmbIdioma.SelectedIndex, 0)],
            PdfA = chkPdfA.Enabled && chkPdfA.Checked,
            Contrasena = txtContrasena.Enabled ? txtContrasena.Text : null,
        };
        if (reemplazar)
        {
            // Mismo archivo, como PDF de un solo documento; se genera aparte y luego se reemplaza.
            g.Formato = FormatoSalida.PdfUnico;
            g.Separar = Separacion.Ninguna;
            g.Ocr = chkOcr.Checked;
            g.PdfA = chkPdfA.Checked;
            g.Contrasena = txtContrasena.Text;
            g.Carpeta = Path.Combine(CarpetaTemporal, "guardar_" + Guid.NewGuid().ToString("N")[..8]);
            g.NombreBase = "documento";
        }
        else if (comoNuevo && _documentoAbierto != null)
            g.NombreBase = Path.GetFileNameWithoutExtension(_documentoAbierto) + " (copia)";

        if (g.Separar == Separacion.CodigoDeBarras && !paginas.Any(p => p.PostProcessingData.Barcode.IsDetectionAttempted))
        {
            Aviso("Para separar por código de barras, elige esa opción ANTES de escanear y vuelve a escanear las hojas.");
            return false;
        }

        _guardando = true;
        Ocupado(true, "Guardando…");
        ActualizarBotones();
        try
        {
            // Si la vista previa ya tiene el OCR de exactamente estas páginas, se reutiliza (guardado inmediato).
            List<string> archivos;
            bool reutilizable = g.Ocr && g.Formato == FormatoSalida.PdfUnico && g.Separar == Separacion.Ninguna && !g.PdfA
                && string.IsNullOrEmpty(g.Contrasena)
                && _versionOcr == _version && _idiomaVistaOcr == g.IdiomaOcr && File.Exists(_vistaOcr);
            if (reemplazar)
            {
                string generado;
                if (reutilizable) generado = _vistaOcr!;
                else
                {
                    Directory.CreateDirectory(g.Carpeta);
                    generado = (await _motor.Guardar(paginas, g, t => { if (!IsDisposed) BeginInvoke(() => Estado(t)); }))[0];
                }
                File.Copy(generado, _documentoAbierto!, overwrite: true);
                try { if (!reutilizable) Directory.Delete(g.Carpeta, true); } catch { }
                archivos = new List<string> { _documentoAbierto! };
                Estado($"Guardado: {Path.GetFileName(_documentoAbierto)} (reemplazado con los cambios).");
                Notificar("Guardado", Path.GetFileName(_documentoAbierto), TipoAviso.Exito);
            }
            else
            {
                if (reutilizable)
                {
                    Directory.CreateDirectory(g.Carpeta);
                    var destino = Motor.RutaLibre(g.Carpeta, g.NombreBase, ".pdf");
                    File.Copy(_vistaOcr!, destino);
                    archivos = new List<string> { destino };
                }
                else archivos = await _motor.Guardar(paginas, g, t => { if (!IsDisposed) BeginInvoke(() => Estado(t)); });
                Estado(archivos.Count == 1 ? $"Guardado: {archivos[0]}" : $"{archivos.Count} archivos guardados en {g.Carpeta}");
                Notificar("Guardado", archivos.Count == 1 ? Path.GetFileName(archivos[0]) : $"{archivos.Count} archivos en {Path.GetFileName(g.Carpeta)}", TipoAviso.Exito);
                // A partir de ahora, «Guardar» actualiza ese mismo PDF.
                if (archivos.Count == 1 && archivos[0].EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                    _documentoAbierto = archivos[0];
                if (chkAbrir.Checked && archivos.Count > 0)
                    Process.Start("explorer.exe", $"/select,\"{archivos[0]}\"");
            }
            _sinGuardar = false;
            return true;
        }
        catch (Exception ex)
        {
            Registro.Escribir("Error al guardar: " + ex);
            Estado("Error al guardar.");
            Aviso("No se pudo guardar:\n\n" + ex.Message +
                  (reemplazar ? "\n\nSi el PDF está abierto en otro programa, ciérralo e inténtalo de nuevo." : ""));
            return false;
        }
        finally
        {
            _guardando = false;
            Ocupado(false);
            ActualizarBotones();
        }
    }

    // ───────────────────────── Páginas ─────────────────────────

    private void AgregarPagina(ProcessedImage img)
    {
        _paginas.Add(img);
        imagenes.Images.Add(Motor.Miniatura(img, TamMiniatura));
        lista.Items.Add(new ListViewItem(TextoPagina(_paginas.Count - 1), imagenes.Images.Count - 1));
        lista.EnsureVisible(lista.Items.Count - 1);
        _sinGuardar = true;
        PedirVista();
    }

    private string TextoPagina(int i)
    {
        var b = _paginas[i].PostProcessingData.Barcode;
        return b.IsDetected ? $"Página {i + 1} · código: {(b.IsPatchT ? "Patch T" : b.DetectedText)}" : $"Página {i + 1}";
    }

    /// <summary>Rota SOLO las páginas seleccionadas. La rotación queda aplicada a la página y se guarda así.</summary>
    private async Task Rotar(int grados)
    {
        await AplanarAnotaciones();
        var sel = lista.SelectedIndices.Cast<int>().ToList();
        if (sel.Count == 0) { Estado("Selecciona la página que quieres rotar (clic en su miniatura)."); return; }
        Instantanea();
        foreach (int i in sel)
        {
            var vieja = _paginas[i];
            _paginas[i] = vieja.WithTransform(new RotationTransform(grados), true);
        }
        _paginaVista = sel.Min();
        RedibujarLista(sel.ToArray());   // regenera miniaturas (y la vista previa) conservando la selección
        Estado(sel.Count == 1 ? $"Página {sel[0] + 1} rotada {grados}°." : $"{sel.Count} páginas rotadas {grados}°.");
    }

    private async Task Mover(int delta)
    {
        await AplanarAnotaciones();
        if (lista.SelectedIndices.Count != 1) return;
        int i = lista.SelectedIndices[0], j = i + delta;
        if (j < 0 || j >= _paginas.Count) return;
        Instantanea();
        (_paginas[i], _paginas[j]) = (_paginas[j], _paginas[i]);
        RedibujarLista(j);
    }

    private async Task EliminarSeleccion()
    {
        await AplanarAnotaciones();
        var sel = lista.SelectedIndices.Cast<int>().OrderByDescending(i => i).ToList();
        if (sel.Count == 0) return;
        Instantanea();
        foreach (var i in sel) { _paginas[i].Dispose(); _paginas.RemoveAt(i); }
        RedibujarLista();
    }

    private void LimpiarTodo()
    {
        VaciarDeshacer();
        foreach (var (o, _) in _filtradas.Values) o.Dispose();
        _filtradas.Clear();
        _capas.Clear();
        visor.Mostrar(null, "", true, TextoVacio);
        foreach (var p in _paginas) p.Dispose();
        _paginas.Clear();
        RedibujarLista();
        Estado("Listo.");
    }

    private void RedibujarLista(params int[] seleccionar)
    {
        var sel = seleccionar.Length > 0 ? seleccionar : lista.SelectedIndices.Cast<int>().ToArray();
        lista.BeginUpdate();
        lista.Items.Clear();
        foreach (Image im in imagenes.Images) im.Dispose();
        imagenes.Images.Clear();
        for (int i = 0; i < _paginas.Count; i++)
        {
            imagenes.Images.Add(Motor.Miniatura(_paginas[i], TamMiniatura));
            lista.Items.Add(new ListViewItem(TextoPagina(i), i));
        }
        foreach (var i in sel.Where(i => i < lista.Items.Count)) lista.Items[i].Selected = true;
        lista.EndUpdate();
        _sinGuardar = true;
        ActualizarBotones();
        PedirVista();
    }

    // ───────────────────────── Ajustes ─────────────────────────

    private void CargarAjustes()
    {
        cmbDriver.SelectedIndex = _aj.Driver switch { "Wia" => 1, "Escl" => 2, _ => 0 };
        cmbOrigen.SelectedIndex = Math.Clamp(_aj.Origen, 0, 2);
        cmbColor.SelectedIndex = Math.Clamp(_aj.Color, 0, 2);
        cmbDpi.SelectedItem = _aj.Dpi.ToString();
        if (cmbDpi.SelectedIndex < 0) cmbDpi.SelectedItem = "300";
        cmbTamano.SelectedIndex = Math.Clamp(_aj.Tamano, 0, 2);
        trkBrillo.Value = Math.Clamp(_aj.Brillo, -100, 100);
        trkContraste.Value = Math.Clamp(_aj.Contraste, -100, 100);
        lblBrillo.Text = trkBrillo.Value.ToString("+0;-0;0");
        lblContraste.Text = trkContraste.Value.ToString("+0;-0;0");
        chkDriver.Checked = _aj.MostrarDriver;
        chkBlanco.Checked = _aj.QuitarEnBlanco;
        chkEnderezar.Checked = _aj.Enderezar;
        chkRecortar.Checked = _aj.RecortarBordes;
        chkOrientacion.Checked = _aj.CorregirOrientacion;
        cmbFiltroEscaneo.SelectedIndex = Math.Clamp(_aj.FiltroEscaneo, 0, Filtros.Todos.Length - 1);
        chkOcr.Checked = _aj.Ocr;
        cmbIdioma.SelectedIndex = Math.Clamp(_aj.IdiomaOcr, 0, 2);
        cmbFormato.SelectedIndex = Math.Clamp(_aj.Formato, 0, 3);
        trkCalidad.Value = Math.Clamp(_aj.CalidadJpg, trkCalidad.Minimum, trkCalidad.Maximum);
        lblCalidad.Text = trkCalidad.Value + "%";
        cmbSeparar.SelectedIndex = Math.Clamp(_aj.Separar, 0, 2);
        txtCarpeta.Text = _aj.Carpeta;
        txtNombre.Text = _aj.NombreBase;
        chkAbrir.Checked = _aj.AbrirCarpeta;
        chkPdfA.Checked = _aj.PdfA;
        // La contraseña no se guarda nunca.
    }

    private void GuardarAjustes()
    {
        _aj.Driver = DriverElegido().ToString();
        _aj.DispositivoId = DispositivoElegido()?.ID ?? _aj.DispositivoId;
        _aj.Origen = cmbOrigen.SelectedIndex;
        _aj.Color = cmbColor.SelectedIndex;
        _aj.Dpi = int.Parse((string)cmbDpi.SelectedItem!);
        _aj.Tamano = cmbTamano.SelectedIndex;
        _aj.Brillo = trkBrillo.Value;
        _aj.Contraste = trkContraste.Value;
        _aj.MostrarDriver = chkDriver.Checked;
        _aj.QuitarEnBlanco = chkBlanco.Checked;
        _aj.Enderezar = chkEnderezar.Checked;
        _aj.RecortarBordes = chkRecortar.Checked;
        _aj.CorregirOrientacion = chkOrientacion.Checked;
        _aj.FiltroEscaneo = Math.Max(0, cmbFiltroEscaneo.SelectedIndex);
        _aj.Ocr = chkOcr.Checked;
        _aj.IdiomaOcr = cmbIdioma.SelectedIndex;
        _aj.Formato = cmbFormato.SelectedIndex;
        _aj.CalidadJpg = trkCalidad.Value;
        _aj.Separar = cmbSeparar.SelectedIndex;
        _aj.Carpeta = txtCarpeta.Text.Trim();
        _aj.NombreBase = txtNombre.Text;
        _aj.AbrirCarpeta = chkAbrir.Checked;
        _aj.PdfA = chkPdfA.Checked;
        _aj.Guardar();
    }

    private void AlCerrar(object? s, FormClosingEventArgs e)
    {
        if (_cancelar != null || _guardando) { e.Cancel = true; Aviso("Espera a que termine la operación en curso."); return; }
        if (_sinGuardar && _paginas.Count > 0 && !Confirmar("El documento tiene cambios sin guardar. ¿Salir de todas formas?"))
        { e.Cancel = true; return; }
        GuardarAjustes();
        _ctsVista?.Cancel();
        foreach (var p in _paginas) p.Dispose();
        _motor.Dispose();
        try { Directory.Delete(CarpetaTemporal, true); } catch { /* en uso: se limpia la próxima vez */ }
    }

    // ───────────────────────── Utilidades ─────────────────────────

    private Driver DriverElegido() => cmbDriver.SelectedIndex switch { 1 => Driver.Wia, 2 => Driver.Escl, _ => Driver.Twain };

    private ScanDevice? DispositivoElegido() =>
        cmbDispositivo.SelectedIndex >= 0 && cmbDispositivo.SelectedIndex < _dispositivos.Count
            ? _dispositivos[cmbDispositivo.SelectedIndex] : null;

    private void ActualizarBotones()
    {
        bool escaneando = _cancelar != null, ocupado = escaneando || _guardando || _editando;
        bool hay = _paginas.Count > 0, sel = lista.SelectedIndices.Count > 0;
        btnEscanear.Enabled = escaneando || (!_guardando && DispositivoElegido() != null);
        btnGuardar.Enabled = hay && !ocupado;
        btnRotarIzq.Enabled = btnRotarDer.Enabled = btnRotar180.Enabled = btnEliminar.Enabled = sel && !ocupado;
        btnAbrir.Enabled = !ocupado;
        btnSubir.Enabled = btnBajar.Enabled = lista.SelectedIndices.Count == 1 && !ocupado;
        btnPagina.Enabled = hay && !ocupado && !_editando;
        btnFiltros.Enabled = hay && !ocupado && !_editando;
        btnDeshacer.Enabled = (_deshacer.Count > 0 || visor.PuedeDeshacer) && !ocupado && !_editando;
        barraEdicion.Enabled = hay && !ocupado;
        btnOtroPrograma.Enabled = hay && !ocupado;
        btnLimpiar.Enabled = hay && !ocupado;
        lblVacio.Visible = !hay;
        btnVolver.Enabled = btnAbrir.Enabled;
        btnGuardarComo.Visible = !_enEscritorio && _documentoAbierto != null;
        btnGuardarComo.Enabled = hay && !ocupado;
        btnAbrirDoc.Enabled = btnBorrarDoc.Enabled = escritorio.Seleccionados.Count > 0 && !ocupado;
        Text = _enEscritorio || (_documentoAbierto == null && !hay) ? "EscanerPro"
            : $"{(_sinGuardar ? "● " : "")}{(_documentoAbierto != null ? Path.GetFileName(_documentoAbierto) : "Escaneo nuevo")} — EscanerPro";

        // Diseño: pulso del botón mientras se escanea, contexto en el encabezado y estado del escáner.
        btnEscanear.Pulsando = escaneando;
        btnEscanear.Icono = escaneando ? Iconos.Detener : Iconos.Escanear;
        lblPaginas.Text = hay ? $"PÁGINAS · {_paginas.Count}" : "PÁGINAS";
        encabezado.Subtitulo = _enEscritorio ? "Escritorio de documentos · " + Path.GetFileName(CarpetaGuardado.TrimEnd('\\'))
            : $"{(_documentoAbierto != null ? Path.GetFileName(_documentoAbierto) : "Escaneo nuevo")}{(_sinGuardar && hay ? " · sin guardar" : "")}";
        if (!encabezado.Ocupado) ActualizarPildora();
    }

    private void ActualizarPildora()
    {
        var d = DispositivoElegido();
        if (d != null) encabezado.Estado(d.Name, Iconos.Escaner, true);
        else encabezado.Estado(btnBuscar.Enabled ? "Sin escáner" : "Buscando escáner…", Iconos.Escaner, !btnBuscar.Enabled);
    }

    private void Ocupado(bool si, string? texto = null)
    {
        barra.Visible = si;
        barra.Activa = si;
        lineaProgreso.Activa = si;
        barraEstado.Ocupado = si;
        encabezado.Ocupado = si;
        if (si)
        {
            // Qué se está haciendo, en pocas palabras, para la píldora del encabezado.
            var t = texto ?? lblEstado.Text;
            var (rotulo, icono) =
                t.Contains("scane", StringComparison.OrdinalIgnoreCase) && !t.StartsWith("Buscando", StringComparison.Ordinal) ? ("Escaneando…", Iconos.Escanear)
                : t.StartsWith("Buscando", StringComparison.Ordinal) ? ("Buscando escáneres…", Iconos.Buscar)
                : t.StartsWith("Guardando", StringComparison.Ordinal) ? (chkOcr.Checked && chkOcr.Enabled ? "Guardando y reconociendo texto…" : "Guardando…", Iconos.Guardar)
                : t.StartsWith("Revisando", StringComparison.Ordinal) ? ("Reconociendo texto…", Iconos.Texto)
                : t.StartsWith("Abriendo", StringComparison.Ordinal) ? ("Abriendo documento…", Iconos.Documento)
                : ("Trabajando…", Iconos.Ajustes);
            encabezado.Estado(rotulo, icono, true);
        }
        else ActualizarPildora();
        if (texto != null) Estado(texto);
    }

    private void Estado(string t) => lblEstado.Text = t;

    /// <summary>Aviso flotante abajo a la derecha (el mismo texto queda también en la barra de estado).</summary>
    private void Notificar(string titulo, string? detalle, TipoAviso tipo)
    {
        if (IsDisposed) return;
        notificacion.MargenInferior = barraEstado.Height;
        notificacion.Mostrar(this, titulo, detalle, tipo);
    }

    /// <summary>Fundido de entrada de la ventana al abrirse.</summary>
    private void AparecerSuave()
    {
        if (Opacity >= 1) return;
        Animacion? a = null;
        a = new Animacion(() => { if (!IsDisposed) Opacity = Math.Min(1.0, a!.Valor); });
        a.Terminada += () => { if (!IsDisposed) Opacity = 1; };
        a.Ir(1, 280, Curvas.SalidaCubica);
        // Por seguridad: si por algún motivo la animación no corre, la ventana se muestra igual.
        var seguro = new System.Windows.Forms.Timer { Interval = 900 };
        seguro.Tick += (_, _) => { seguro.Stop(); seguro.Dispose(); if (!IsDisposed && Opacity < 1) Opacity = 1; };
        seguro.Start();
    }
    private void Aviso(string t) => MessageBox.Show(this, t, "EscanerPro", MessageBoxButtons.OK, MessageBoxIcon.Information);
    private bool Confirmar(string t) => MessageBox.Show(this, t, "EscanerPro", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    /// <summary>Barra inferior de estado (punto de estado + texto + barra de progreso animada).</summary>
    private Control BarraEstado(Label texto, Control? derecha = null)
    {
        barraEstado.Controls.Add(texto);
        if (derecha != null)
        {
            // La barra de progreso, fina y centrada verticalmente a la derecha.
            var hueco = new Panel { Dock = DockStyle.Right, Width = derecha.Width + 8, Padding = new Padding(8, 9, 0, 9), BackColor = barraEstado.BackColor };
            derecha.Dock = DockStyle.Fill;
            hueco.Controls.Add(derecha);
            barraEstado.Controls.Add(hueco);
        }
        return barraEstado;
    }

    /// <summary>
    /// La rueda del mouse sobre listas y deslizadores del panel NO cambia su valor: desplaza el panel.
    /// (Solo una lista abierta con clic responde a la rueda.) Así no se cambia una opción sin querer.
    /// </summary>
    private static void RuedaSoloDesplaza(Control raiz, ScrollableControl panel)
    {
        foreach (Control c in raiz.Controls)
        {
            if (c is ComboBox or TrackBar or NumericUpDown)
                c.MouseWheel += (s, e) =>
                {
                    if (s is ComboBox { DroppedDown: true }) return;
                    if (e is HandledMouseEventArgs h) h.Handled = true;
                    var pos = panel.AutoScrollPosition;
                    panel.AutoScrollPosition = new Point(-pos.X, Math.Max(0, -pos.Y - e.Delta));
                };
            RuedaSoloDesplaza(c, panel);
        }
    }

    private static ComboBox Combo(params string[] items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        EstiloCombo.Aplicar(c);
        c.Items.AddRange(items);
        return c;
    }

    private static TrackBar Deslizador(int min, int max) =>
        new() { Minimum = min, Maximum = max, TickStyle = TickStyle.None, Dock = DockStyle.Fill, Height = 28, AutoSize = false,
               MaximumSize = new Size(10000, 28), MinimumSize = new Size(50, 28), BackColor = Tema.Superficie };

    private static Label Valor() => new()
    {
        AutoSize = false, Size = new Size(42, 24), Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleCenter,
        Font = Tema.SemiboldPequena, ForeColor = Tema.AcentoTexto, BackColor = Tema.AcentoSuave,
    };
    private static Label Nota(string t) => new() { Text = t, ForeColor = Tema.TextoTenue, Font = Tema.Pequena, AutoSize = true };
    private static CheckBox Check(string texto) => new CasillaModerna { Text = texto, AutoSize = true };

    private static Control Par(Control izquierda, Control derecha, int anchoDerecha = 0)
    {
        var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = Padding.Empty };
        p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        p.ColumnStyles.Add(anchoDerecha > 0 ? new ColumnStyle(SizeType.Absolute, anchoDerecha) : new ColumnStyle(SizeType.AutoSize));
        izquierda.Margin = Padding.Empty;
        derecha.Margin = new Padding(6, 0, 0, 0);
        if (izquierda is not TrackBar) izquierda.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        p.Controls.Add(izquierda, 0, 0);
        p.Controls.Add(derecha, 1, 0);
        return p;
    }

    /// <summary>Botón de la barra principal (redondeado, con ícono y transiciones). <paramref name="primario"/>: azul de acción.</summary>
    private static BotonModerno Boton(string texto, string? icono = null, bool primario = false, bool espejo = false, bool menu = false) => new()
    {
        Text = texto, Icono = icono, IconoEspejo = espejo, Menu = menu, AutoSize = true,
        Estilo = primario ? EstiloBoton.Primario : EstiloBoton.Normal,
        Font = primario ? Tema.Semibold : Tema.Normal,
        MinimumSize = new Size(primario ? 112 : 0, Tema.AltoBoton), Height = Tema.AltoBoton,
        Margin = new Padding(0, 0, 6, 4),
    };

    private static Control Separador() => new Label { Width = 1, Height = 24, BackColor = Tema.Borde, Margin = new Padding(6, 5, 12, 0) };

    private static void Fila(TableLayoutPanel t, string etiqueta, Control c)
    {
        t.Controls.Add(new Label
        {
            Text = etiqueta, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 6, 3), ForeColor = Tema.TextoSecundario,
        }, 0, t.RowCount);
        c.Margin = new Padding(0, 3, 0, 3);
        t.Controls.Add(c, 1, t.RowCount);
        t.RowCount++;
    }

    private static void FilaCompleta(TableLayoutPanel t, Control c)
    {
        c.Margin = new Padding(0, 2, 0, 2);
        t.Controls.Add(c, 0, t.RowCount);
        t.SetColumnSpan(c, 2);
        t.RowCount++;
    }
}
