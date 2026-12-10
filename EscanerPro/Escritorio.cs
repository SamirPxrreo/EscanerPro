using System.Drawing.Drawing2D;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace EscanerPro;

/// <summary>
/// Escritorio de documentos: árbol de carpetas a la izquierda y, a la derecha, los documentos de la
/// carpeta elegida con la miniatura de su primera página. Doble clic abre el documento en el editor.
/// </summary>
public sealed class Escritorio : UserControl
{
    private const int TamMini = 150;
    private static readonly string[] Extensiones = { ".pdf", ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".bmp" };
    private static readonly Color Fondo = Tema.Fondo;

    private readonly TreeView arbol = new()
    {
        Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, HideSelection = false, ShowLines = false,
        FullRowSelect = true, ItemHeight = 30, BackColor = Tema.Superficie, ForeColor = Tema.Texto, Indent = 18,
    };
    private readonly ListView grilla = new()
    {
        Dock = DockStyle.Fill, View = View.LargeIcon, BorderStyle = BorderStyle.None, BackColor = Fondo, ForeColor = Tema.Texto,
        MultiSelect = true, HideSelection = false, LabelEdit = true, ShowItemToolTips = true
    };
    private readonly ImageList miniaturas = new() { ImageSize = new Size(TamMini, TamMini), ColorDepth = ColorDepth.Depth32Bit };
    private readonly Label lblRuta = new CabeceraRuta
    {
        Dock = DockStyle.Top, Height = 44, BackColor = Tema.Superficie, ForeColor = Tema.Texto, Font = Tema.Semibold,
    };
    private readonly Label lblVacio = new MensajeVacio
    {
        Dock = DockStyle.Fill, Icono = Iconos.Carpeta,
        Text = "No hay documentos en esta carpeta.\n\nPulsa «Escanear» para crear uno nuevo,\no elige otra carpeta a la izquierda."
    };
    private readonly ContextMenuStrip menu = new();
    private CancellationTokenSource? _ctsMinis;

    /// <summary>Se pide abrir un documento en el editor.</summary>
    public event Action<string>? AbrirDocumento;
    /// <summary>El usuario eligió otra carpeta (allí se guardan los escaneos nuevos).</summary>
    public event Action<string>? CarpetaCambiada;
    /// <summary>Cambió la selección (para activar botones).</summary>
    public event Action? SeleccionCambiada;
    /// <summary>Mensaje para la barra de estado.</summary>
    public event Action<string>? Mensaje;

    public string Carpeta { get; private set; } = "";
    public IReadOnlyList<string> Seleccionados => grilla.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag!).ToList();

    public Escritorio()
    {
        Dock = DockStyle.Fill;
        DoubleBuffered = true;
        BackColor = Fondo;
        grilla.LargeImageList = miniaturas;
        Tema.EstiloExplorador(arbol);
        Tema.EstiloExplorador(grilla);

        var izquierda = new Panel { Dock = DockStyle.Left, Width = 240, BackColor = arbol.BackColor, Padding = new Padding(6, 0, 0, 0) };
        izquierda.Controls.Add(arbol);
        var cabecera = new Label
        {
            Dock = DockStyle.Top, Height = 44, Text = "CARPETAS", ForeColor = Tema.TextoSecundario, BackColor = arbol.BackColor,
            Font = Tema.Etiqueta, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 2, 0, 0)
        };
        cabecera.Paint += (_, e) => e.Graphics.FillRectangle(Pinceles.De(Tema.Borde), 0, cabecera.Height - 1, cabecera.Width, 1);
        izquierda.Controls.Add(cabecera);
        var derecha = new Panel { Dock = DockStyle.Fill, BackColor = Fondo };
        derecha.Controls.Add(grilla);
        derecha.Controls.Add(lblVacio);
        derecha.Controls.Add(lblRuta);
        lblVacio.BackColor = Fondo;

        Controls.Add(derecha);
        Controls.Add(new Splitter { Dock = DockStyle.Left, Width = 3, BackColor = Tema.Borde });
        Controls.Add(izquierda);

        menu.Items.Add("Abrir", null, (_, _) => AbrirSeleccionado());
        menu.Items.Add("Mostrar en el Explorador", null, (_, _) => MostrarEnExplorador());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Cambiar nombre", null, (_, _) => grilla.SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.BeginEdit());
        menu.Items.Add("Duplicar", null, (_, _) => Duplicar());
        menu.Items.Add("Eliminar (a la papelera)", null, (_, _) => Eliminar());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Actualizar", null, (_, _) => Refrescar());
        menu.Opening += (_, e) =>
        {
            bool hay = grilla.SelectedItems.Count > 0;
            foreach (ToolStripItem it in menu.Items) if (it.Text != "Actualizar" && it is not ToolStripSeparator) it.Enabled = hay;
            menu.Items[3].Enabled = grilla.SelectedItems.Count == 1;
        };
        grilla.ContextMenuStrip = menu;

        grilla.ItemActivate += (_, _) => AbrirSeleccionado();
        grilla.SelectedIndexChanged += (_, _) => { SeleccionCambiada?.Invoke(); InformarSeleccion(); };
        grilla.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) Eliminar();
            else if (e.KeyCode == Keys.F2) grilla.SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.BeginEdit();
            else if (e.KeyCode == Keys.F5) Refrescar();
            else if (e.Control && e.KeyCode == Keys.A) foreach (ListViewItem it in grilla.Items) it.Selected = true;
        };
        grilla.AfterLabelEdit += Renombrar;

        arbol.BeforeExpand += (_, e) => CargarSubcarpetas(e.Node!);
        arbol.AfterSelect += (_, e) =>
        {
            if (e.Node?.Tag is string ruta && !string.Equals(ruta, Carpeta, StringComparison.OrdinalIgnoreCase))
            {
                Cargar(ruta);
                CarpetaCambiada?.Invoke(ruta);
            }
        };
    }

    // ───────────────────────── Árbol de carpetas ─────────────────────────

    /// <summary>Muestra el árbol con la carpeta de escaneos y Documentos, y abre <paramref name="carpeta"/>.</summary>
    public void Iniciar(string carpeta, string? seleccionar = null)
    {
        arbol.BeginUpdate();
        arbol.Nodes.Clear();
        var documentos = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var raices = new List<string>();
        var raizEscaneos = Directory.Exists(carpeta) ? carpeta : null;
        if (raizEscaneos != null && !EstaDentro(raizEscaneos, documentos)) raices.Add(raizEscaneos);
        raices.Add(documentos);
        raices.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        foreach (var r in raices.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
            arbol.Nodes.Add(NuevoNodo(r, r == documentos ? "Documentos" : r.EndsWith("Desktop", StringComparison.OrdinalIgnoreCase) || r.EndsWith("Escritorio", StringComparison.OrdinalIgnoreCase) ? "Escritorio de Windows" : Path.GetFileName(r)));
        arbol.EndUpdate();
        IrACarpeta(carpeta, seleccionar);
    }

    /// <summary>Abre una carpeta, marcándola en el árbol (expande el camino hasta ella).</summary>
    public void IrACarpeta(string carpeta, string? seleccionar = null)
    {
        try { Directory.CreateDirectory(carpeta); } catch { }
        var nodo = BuscarNodo(carpeta);
        Carpeta = carpeta;   // antes de seleccionar el nodo, para que AfterSelect no recargue
        if (nodo != null) arbol.SelectedNode = nodo;
        Cargar(carpeta, seleccionar);
    }

    private static TreeNode NuevoNodo(string ruta, string? texto = null)
    {
        var n = new TreeNode(texto ?? Path.GetFileName(ruta)) { Tag = ruta };
        try { if (Directory.EnumerateDirectories(ruta).Any(d => !Oculta(d))) n.Nodes.Add(new TreeNode("…")); } catch { }
        return n;
    }

    private static bool Oculta(string d)
    {
        try { return (File.GetAttributes(d) & (FileAttributes.Hidden | FileAttributes.System)) != 0 || Path.GetFileName(d).StartsWith('.'); }
        catch { return true; }
    }

    private static void CargarSubcarpetas(TreeNode n)
    {
        if (n.Nodes.Count != 1 || n.Nodes[0].Tag != null) return;   // ya cargado
        n.Nodes.Clear();
        try
        {
            foreach (var d in Directory.EnumerateDirectories((string)n.Tag!).Where(d => !Oculta(d)).OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase))
                n.Nodes.Add(NuevoNodo(d));
        }
        catch { /* sin permiso */ }
    }

    private TreeNode? BuscarNodo(string carpeta)
    {
        foreach (TreeNode raiz in arbol.Nodes)
        {
            var r = (string)raiz.Tag!;
            if (!EstaDentro(carpeta, r)) continue;
            var nodo = raiz;
            var resto = Path.GetRelativePath(r, carpeta);
            if (resto == ".") return nodo;
            foreach (var parte in resto.Split(Path.DirectorySeparatorChar))
            {
                CargarSubcarpetas(nodo);
                var hijo = nodo.Nodes.Cast<TreeNode>().FirstOrDefault(h => string.Equals(Path.GetFileName((string)h.Tag!), parte, StringComparison.OrdinalIgnoreCase));
                if (hijo == null) return nodo;
                nodo.Expand();
                nodo = hijo;
            }
            return nodo;
        }
        return null;
    }

    private static bool EstaDentro(string ruta, string raiz)
    {
        var a = Path.GetFullPath(ruta).TrimEnd('\\') + "\\";
        var b = Path.GetFullPath(raiz).TrimEnd('\\') + "\\";
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
    }

    public void NuevaCarpeta()
    {
        var nombre = "Nueva carpeta";
        int n = 2;
        while (Directory.Exists(Path.Combine(Carpeta, nombre))) nombre = $"Nueva carpeta ({n++})";
        var ruta = Path.Combine(Carpeta, nombre);
        try { Directory.CreateDirectory(ruta); }
        catch (Exception ex) { MessageBox.Show(this, "No se pudo crear la carpeta:\n\n" + ex.Message, "EscanerPro"); return; }
        var padre = arbol.SelectedNode;
        if (padre != null)
        {
            CargarSubcarpetas(padre);
            var nodo = NuevoNodo(ruta);
            padre.Nodes.Add(nodo);
            padre.Expand();
            arbol.LabelEdit = true;
            nodo.BeginEdit();
            arbol.AfterLabelEdit -= RenombrarCarpeta;
            arbol.AfterLabelEdit += RenombrarCarpeta;
        }
    }

    private void RenombrarCarpeta(object? s, NodeLabelEditEventArgs e)
    {
        arbol.LabelEdit = false;
        if (e.Node?.Tag is not string vieja || string.IsNullOrWhiteSpace(e.Label)) return;
        var nueva = Path.Combine(Path.GetDirectoryName(vieja)!, e.Label.Trim());
        try { Directory.Move(vieja, nueva); e.Node.Tag = nueva; }
        catch (Exception ex) { e.CancelEdit = true; MessageBox.Show(this, "No se pudo cambiar el nombre:\n\n" + ex.Message, "EscanerPro"); }
    }

    // ───────────────────────── Documentos ─────────────────────────

    public void Refrescar(string? seleccionar = null) => Cargar(Carpeta, seleccionar ?? Seleccionados.FirstOrDefault());

    private void Cargar(string carpeta, string? seleccionar = null)
    {
        Carpeta = carpeta;
        lblRuta.Text = carpeta;
        _ctsMinis?.Cancel();
        var cts = _ctsMinis = new CancellationTokenSource();

        List<FileInfo> archivos;
        try
        {
            archivos = new DirectoryInfo(carpeta).EnumerateFiles()
                .Where(f => Extensiones.Contains(f.Extension.ToLowerInvariant()) && (f.Attributes & FileAttributes.Hidden) == 0)
                .OrderByDescending(f => f.LastWriteTime).ToList();
        }
        catch { archivos = new(); }

        grilla.BeginUpdate();
        grilla.Items.Clear();
        foreach (Image im in miniaturas.Images) im.Dispose();
        miniaturas.Images.Clear();
        using (var espera = Marco(null, 1, ""))
        {
            miniaturas.Images.Add((Image)espera.Clone());
        }
        foreach (var f in archivos)
        {
            var it = new ListViewItem(Path.GetFileNameWithoutExtension(f.Name), 0)
            {
                Tag = f.FullName,
                ToolTipText = $"{f.Name}\n{f.LastWriteTime:dd/MM/yyyy HH:mm} · {Tamano(f.Length)}"
            };
            grilla.Items.Add(it);
            if (seleccionar != null && string.Equals(f.FullName, seleccionar, StringComparison.OrdinalIgnoreCase))
            {
                it.Selected = true;
                it.Focused = true;
            }
        }
        grilla.EndUpdate();
        grilla.SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.EnsureVisible();
        lblVacio.Visible = archivos.Count == 0;
        grilla.Visible = archivos.Count > 0;
        Mensaje?.Invoke(archivos.Count == 0 ? "Carpeta vacía." : $"{archivos.Count} documento(s) en {Path.GetFileName(carpeta)}. Doble clic para abrir.");
        SeleccionCambiada?.Invoke();
        _ = CargarMiniaturas(archivos.Select(a => a.FullName).ToList(), cts.Token);
    }

    private async Task CargarMiniaturas(List<string> rutas, CancellationToken ct)
    {
        foreach (var ruta in rutas)
        {
            if (ct.IsCancellationRequested) return;
            Bitmap mini;
            try { mini = await Task.Run(() => CrearMiniatura(ruta), ct); }
            catch (OperationCanceledException) { return; }
            catch { continue; }
            if (ct.IsCancellationRequested || IsDisposed) { mini.Dispose(); return; }
            var it = grilla.Items.Cast<ListViewItem>().FirstOrDefault(i => (string)i.Tag! == ruta);
            if (it == null) { mini.Dispose(); continue; }
            miniaturas.Images.Add(mini);
            it.ImageIndex = miniaturas.Images.Count - 1;
        }
    }

    private static async Task<Bitmap> CrearMiniatura(string ruta)
    {
        var ext = Path.GetExtension(ruta).ToLowerInvariant();
        if (ext != ".pdf")
        {
            using var fs = new MemoryStream(File.ReadAllBytes(ruta));   // sin bloquear el archivo
            using var img = Image.FromStream(fs);
            return Marco(img, 1, ext.TrimStart('.').ToUpperInvariant());
        }
        try
        {
            var (primera, paginas) = await RenderPrimeraPagina(ruta, TamMini * 2);
            using (primera) return Marco(primera, paginas, "PDF");
        }
        catch
        {
            return Marco(null, 1, "PDF 🔒");   // protegido con contraseña o dañado
        }
    }

    /// <summary>Dibuja la primera página de un PDF (sin dejar el archivo bloqueado).</summary>
    public static async Task<(Bitmap, int)> RenderPrimeraPagina(string ruta, int ancho)
    {
        var bytes = await File.ReadAllBytesAsync(ruta);
        using var entrada = new InMemoryRandomAccessStream();
        await entrada.WriteAsync(bytes.AsBuffer());
        entrada.Seek(0);
        var doc = await PdfDocument.LoadFromStreamAsync(entrada);
        using var pagina = doc.GetPage(0);
        using var salida = new InMemoryRandomAccessStream();
        await pagina.RenderToStreamAsync(salida, new PdfPageRenderOptions { DestinationWidth = (uint)ancho });
        using var st = salida.AsStream();
        using var tmp = new Bitmap(st);
        return (new Bitmap(tmp), (int)doc.PageCount);
    }

    /// <summary>Miniatura con aspecto de hoja: sombra, pila si tiene varias páginas y una etiqueta.</summary>
    private static Bitmap Marco(Image? pagina, int paginas, string etiqueta)
    {
        var lienzo = new Bitmap(TamMini, TamMini, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(lienzo);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        int margen = 10, pila = paginas > 1 ? 6 : 0;
        int maxW = TamMini - margen * 2 - pila, maxH = TamMini - margen * 2 - pila;
        Size tam = pagina == null ? new Size((int)(maxH * 0.77), maxH) : Ajustar(pagina.Size, maxW, maxH);
        int x = (TamMini - tam.Width - pila) / 2, y = (TamMini - tam.Height - pila) / 2;

        using var borde = new Pen(Color.FromArgb(205, 212, 222));
        // Hojas de abajo (documento de varias páginas), con un borde suave.
        for (int k = pila; k > 0; k -= 3)
        {
            var r = new Rectangle(x + k, y + k, tam.Width, tam.Height);
            g.FillRectangle(Brushes.White, r);
            g.DrawRectangle(borde, r);
        }
        // Sombra difusa (varias capas) bajo la hoja.
        Tema.Sombra(g, new RectangleF(x, y, tam.Width, tam.Height), 2, 4, 30, 2f);
        g.FillRectangle(Brushes.White, x, y, tam.Width, tam.Height);
        if (pagina != null) g.DrawImage(pagina, x, y, tam.Width, tam.Height);
        else
        {
            using var f = new Font(Tema.FamiliaTexto, 8.75f);   // fuentes propias: esto corre en segundo plano
            TextRenderer.DrawText(g, etiqueta == "" ? "…" : etiqueta, f, new Rectangle(x, y, tam.Width, tam.Height), Tema.TextoTenue,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        g.DrawRectangle(borde, x, y, tam.Width - 1, tam.Height - 1);

        if (pagina != null)
        {
            // Etiqueta del tipo (PDF en rojo, imágenes en azul) como una pastilla redondeada.
            var texto = paginas > 1 ? $"{etiqueta} · {paginas}" : etiqueta;
            using var f = new Font(Tema.FamiliaSemibold, 7.5f);
            var medida = TextRenderer.MeasureText(texto, f, Size.Empty, TextFormatFlags.NoPadding);
            var r = new Rectangle(x + tam.Width - medida.Width - 14, y + tam.Height - medida.Height - 10, medida.Width + 10, medida.Height + 4);
            using var fondo = new SolidBrush(etiqueta == "PDF" ? Color.FromArgb(220, 38, 38) : Tema.Acento);
            using (var ruta = Tema.Redondeado(r, r.Height / 2f)) g.FillPath(fondo, ruta);
            TextRenderer.DrawText(g, texto, f, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        return lienzo;
    }

    private static Size Ajustar(Size s, int maxW, int maxH)
    {
        double k = Math.Min((double)maxW / s.Width, (double)maxH / s.Height);
        return new Size(Math.Max(1, (int)(s.Width * k)), Math.Max(1, (int)(s.Height * k)));
    }

    private static string Tamano(long b) => b < 1024 * 1024 ? $"{b / 1024.0:0} KB" : $"{b / 1024.0 / 1024.0:0.0} MB";

    private void InformarSeleccion()
    {
        var sel = Seleccionados;
        if (sel.Count == 1) Mensaje?.Invoke($"{Path.GetFileName(sel[0])} · {File.GetLastWriteTime(sel[0]):dd/MM/yyyy HH:mm}");
        else if (sel.Count > 1) Mensaje?.Invoke($"{sel.Count} documentos seleccionados.");
    }

    // ───────────────────────── Acciones ─────────────────────────

    public void AbrirSeleccionado()
    {
        var sel = Seleccionados;
        if (sel.Count > 0) AbrirDocumento?.Invoke(sel[0]);
    }

    public void MostrarEnExplorador()
    {
        var sel = Seleccionados;
        if (sel.Count > 0) System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{sel[0]}\"");
        else System.Diagnostics.Process.Start("explorer.exe", $"\"{Carpeta}\"");
    }

    public void Eliminar()
    {
        var sel = Seleccionados;
        if (sel.Count == 0) return;
        var texto = sel.Count == 1 ? $"¿Enviar «{Path.GetFileName(sel[0])}» a la papelera de reciclaje?" : $"¿Enviar {sel.Count} documentos a la papelera de reciclaje?";
        if (MessageBox.Show(this, texto, "EscanerPro", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        foreach (var f in sel)
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch (Exception ex) { MessageBox.Show(this, $"No se pudo eliminar {Path.GetFileName(f)}:\n\n{ex.Message}", "EscanerPro"); }
        }
        Refrescar();
    }

    private void Duplicar()
    {
        string? ultimo = null;
        foreach (var f in Seleccionados)
        {
            var nombre = Path.GetFileNameWithoutExtension(f) + " (copia)";
            var destino = Motor.RutaLibre(Path.GetDirectoryName(f)!, nombre, Path.GetExtension(f));
            try { File.Copy(f, destino); ultimo = destino; }
            catch (Exception ex) { MessageBox.Show(this, "No se pudo duplicar:\n\n" + ex.Message, "EscanerPro"); }
        }
        Refrescar(ultimo);
    }

    private void Renombrar(object? s, LabelEditEventArgs e)
    {
        if (e.Label == null) return;
        var it = grilla.Items[e.Item];
        var viejo = (string)it.Tag!;
        var nombre = e.Label.Trim();
        if (nombre.Length == 0 || nombre.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            e.CancelEdit = true;
            MessageBox.Show(this, "Ese nombre no es válido.", "EscanerPro");
            return;
        }
        var nuevo = Path.Combine(Path.GetDirectoryName(viejo)!, nombre + Path.GetExtension(viejo));
        if (string.Equals(nuevo, viejo, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            if (File.Exists(nuevo)) throw new IOException("Ya existe un documento con ese nombre.");
            File.Move(viejo, nuevo);
            it.Tag = nuevo;
            RenombradoArchivo?.Invoke(viejo, nuevo);
        }
        catch (Exception ex)
        {
            e.CancelEdit = true;
            MessageBox.Show(this, "No se pudo cambiar el nombre:\n\n" + ex.Message, "EscanerPro");
        }
    }

    /// <summary>Un documento cambió de nombre (por si está abierto en el editor).</summary>
    public event Action<string, string>? RenombradoArchivo;

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _ctsMinis?.Cancel(); foreach (Image im in miniaturas.Images) im.Dispose(); }
        base.Dispose(disposing);
    }
}
