namespace EscanerPro;

/// <summary>
/// Ventana «Configuración»: carpeta donde se guardan los escaneos (por defecto Documentos\Escáner Pro),
/// versión instalada y búsqueda manual de actualizaciones.
/// </summary>
public sealed class VentanaConfiguracion : Form
{
    private readonly Label txtCarpeta = new() { Dock = DockStyle.Fill, Font = Tema.Semibold, BackColor = Tema.Superficie, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 8, 0), AutoEllipsis = true };
    public string Carpeta => txtCarpeta.Text;
    public bool BuscarActualizacionPedido { get; private set; }
    public bool DriverPedido { get; private set; }

    public VentanaConfiguracion(string carpetaActual)
    {
        Text = "Configuración — EscanerPro";
        Font = Tema.Normal;
        BackColor = Tema.Fondo;
        ForeColor = Tema.Texto;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 380);
        Padding = new Padding(20);
        txtCarpeta.Text = carpetaActual;

        var tabla = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoSize = true };
        Label Titulo(string t) => new() { Text = t, Font = Tema.TituloTarjeta, AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
        Label Nota(string t) => new() { Text = t, Font = Tema.Pequena, ForeColor = Tema.TextoSecundario, AutoSize = true, MaximumSize = new Size(570, 0), Margin = new Padding(0, 0, 0, 8) };
        BotonModerno Boton(string t, string icono, bool primario = false) => new()
        {
            Text = t, Icono = icono, AutoSize = true, Estilo = primario ? EstiloBoton.Primario : EstiloBoton.Normal,
            MinimumSize = new Size(0, 34), Margin = new Padding(0, 0, 8, 0),
        };

        tabla.Controls.Add(Titulo("Carpeta donde se guardan los escaneos"));
        tabla.Controls.Add(Nota("Al pulsar «Guardar», el documento se guarda aquí automáticamente, sin preguntar."));
        var campo = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(1), BackColor = Tema.Borde, Margin = new Padding(0, 0, 0, 8) };
        campo.Controls.Add(txtCarpeta);
        tabla.Controls.Add(campo);

        var filaCarpeta = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 18) };
        var btnCambiar = Boton("Cambiar carpeta…", Iconos.AbrirCarpeta);
        var btnPredeterminada = Boton("Usar la predeterminada", Iconos.Deshacer);
        var btnAbrir = Boton("Abrir carpeta", Iconos.Carpeta);
        filaCarpeta.Controls.AddRange(new Control[] { btnCambiar, btnPredeterminada, btnAbrir });
        tabla.Controls.Add(filaCarpeta);

        tabla.Controls.Add(Titulo("Actualizaciones"));
        tabla.Controls.Add(Nota($"Versión instalada: {Actualizador.VersionActual}. Al abrir, EscanerPro revisa si hay una versión nueva."));
        var btnBuscar = Boton("Buscar actualizaciones ahora", Iconos.Actualizar);
        var filaAct = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var btnDriver = Boton("Revisar driver de impresión", Iconos.Ajustes);
        filaAct.Controls.AddRange(new Control[] { btnBuscar, btnDriver });
        tabla.Controls.Add(filaAct);

        var pie = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var btnAceptar = Boton("Aceptar", Iconos.Ok, primario: true);
        btnAceptar.Margin = new Padding(8, 0, 0, 0);
        var btnCancelar = Boton("Cancelar", Iconos.Detener);
        pie.Controls.AddRange(new Control[] { btnAceptar, btnCancelar });
        btnAceptar.DialogResult = DialogResult.OK;
        btnCancelar.DialogResult = DialogResult.Cancel;
        AcceptButton = btnAceptar;
        CancelButton = btnCancelar;

        Controls.Add(tabla);
        Controls.Add(pie);

        btnCambiar.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { SelectedPath = Directory.Exists(Carpeta) ? Carpeta : Ajustes.CarpetaPredeterminada, Description = "Carpeta donde guardar los escaneos", UseDescriptionForTitle = true };
            if (d.ShowDialog(this) == DialogResult.OK) txtCarpeta.Text = d.SelectedPath;
        };
        btnPredeterminada.Click += (_, _) => txtCarpeta.Text = Ajustes.CarpetaPredeterminada;
        btnAbrir.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(Carpeta);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Carpeta) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show(this, "No se pudo abrir la carpeta:\n\n" + ex.Message, "EscanerPro", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        btnBuscar.Click += (_, _) => { BuscarActualizacionPedido = true; DialogResult = DialogResult.OK; };
        btnDriver.Click += (_, _) => { DriverPedido = true; DialogResult = DialogResult.OK; };
    }
}
