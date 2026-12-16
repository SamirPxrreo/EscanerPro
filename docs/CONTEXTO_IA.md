# EscanerPro: contexto técnico (para personas u otras IA que vayan a modificarlo)

Léelo entero antes de tocar código. Resume la arquitectura, las decisiones y las trampas que ya costaron tiempo.

## Resumen

- WinForms, **.NET 10** (`net10.0-windows10.0.19041.0`), x64, publicado *self-contained* (no requiere .NET instalado).
- Escaneo, imágenes y PDF con **NAPS2.Sdk 1.6.1** (`ScanningContext`, `ScanController`, `ProcessedImage`, `PdfExporter`).
- OCR con **Tesseract** (vía NAPS2), idiomas en `EscanerPro/tessdata` (spa, eng, versión *fast*).
- Interfaz 100 % en **español**. Los usuarios son una oficina con impresoras Ricoh M 320F, una HP M127fn y una Epson L355.
- Todo el código, los identificadores y los comentarios están en español. Mantener ese estilo.

## Mapa de archivos (`EscanerPro/`)

| Archivo | Responsabilidad |
|---|---|
| `Program.cs` | Entrada (`Application.Run(new VentanaPrincipal())`). |
| `VentanaPrincipal.cs` | Ventana y todo el flujo: escritorio ↔ documento, escaneo (reintentos, despertar impresora, dúplex), lista de páginas, deshacer (instantáneas), editor (barra, firmas, OCR de página), filtros, guardar, ajustes, actualizaciones. Es el archivo grande (~2000 líneas). |
| `Motor.cs` | Envoltura de NAPS2: búsqueda de escáneres (incluye `BuscarEnRed`: eSCL + puertos TCP/IP de Windows + IPs recordadas + WIA/WSD + WS-Discovery), `Escanear`, despertar la Ricoh por IPP, exportar PDF, separar documentos, `DesdeImagen` (Bitmap → ProcessedImage), `ReconocerTexto` (OCR con cajas). Agregar escáner WSD a Windows (`AgregarWsdAWindows`, WinRT `DeviceInformation.Pairing`). |
| `Herramientas.cs` | Operaciones sobre páginas (`ProcessedImage`): mejorar, B/N, recortar, enderezar, orientación (OCR), vista (`Vista` = bitmap reducido), `EstamparAnotaciones`, `AplicarFiltro`. |
| `Filtros.cs` | Filtros tipo CamScanner sobre `Bitmap` (arreglos de bytes + `Parallel.For`). La clave es `Normalizar`: estima el color del papel por celdas (percentil 90), dilata y suaviza el mapa y divide → fondo blanco sin sombras. Luego `PuntoNegro`, que usa la mediana de la «tinta», no un percentil, para que un sello grande no mande. |
| `VisorPaginas.cs` | Control propio que dibuja la página (zoom, desplazamiento, cambio de página) y es el **editor**: herramientas, selección/arrastre/manijas, editor de texto en línea, selección de texto OCR, modo «Editar texto», efectos animados (`IniciarEfecto(EfectoVisor.Escaneo/Ocr)`). |
| `Anotaciones.cs` | Modelo del editor: `Herramienta`, `Anotacion` y subclases (imagen, texto, resaltado, rectángulo, corrector, trazo, `AnotTextoEditado`), `CapaAnotaciones` (una por página, con historial y `Estampar`). |
| `OcrTexto.cs` | `OcrTexto.Reconocer` → `TextoPagina` (líneas y palabras con cajas normalizadas y estilo estimado: tamaño, color, fondo, negrita, Arial/Times). |
| `Escritorio.cs` | Escritorio de documentos: árbol con **una sola raíz, la carpeta de guardado** (`Ajustes.Carpeta`, por defecto `Documentos\Escáner Pro` = `Ajustes.CarpetaPredeterminada`) + cuadrícula de miniaturas (PDF con `Windows.Data.Pdf`). No navega fuera de esa carpeta. |
| `Configuracion.cs` | Ventana «Configuración»: cambiar/restablecer la carpeta de guardado, abrirla, buscar actualizaciones. |
| `Tema.cs` | Paleta, fuentes, radios, `Iconos` (glifos de Segoe Fluent Icons / MDL2). |
| `Controles.cs` | Controles propios y animación: `Animador` (un solo Timer para todo), `Animacion`, `Bucle`, `BotonModerno`, `CasillaModerna`, `CampoTexto`, `EstiloCombo`, `PanelTarjeta`, `BarraProgresoAnimada`, `BarraEstadoModerna`, `Encabezado`, `Notificacion` (toasts), `Transicion`. |
| `Logo.cs` | Logo dibujado por código y generación del `.ico`. |
| `Actualizador.cs` | Consulta `api.github.com/repos/SamirPxrreo/EscanerPro/releases/latest`, compara con la versión del ensamblado y descarga el asset `Instalar_EscanerPro_*.exe`. |
| `Errores.cs` | Mensajes claros para excepciones de NAPS2 y `Registro.Escribir` (→ `%APPDATA%\EscanerPro\registro.log`). |
| `Ajustes.cs` | Preferencias en `%APPDATA%\EscanerPro\ajustes.json`. |

`Instalador/Program.cs`: instalador propio en un único `.exe` (self-contained, single-file).
- Lleva la app como recurso `paquete.zip`, que **genera `publicar.ps1`** y no está en git.
- Instala en `%LOCALAPPDATA%\Programs\EscanerPro` sin pedir administrador.
- Crea accesos directos y la entrada de «Aplicaciones» (HKCU Uninstall), con `Desinstalar.cmd`.
- Con `/actualizar` espera a que EscanerPro se cierre, instala sin preguntas y la vuelve a abrir.

**Instalador combinado de la oficina** (`Instalar_Oficina_CoWorking.exe`): mismo proyecto con
`dotnet publish Instalador -c Release -p:Oficina=true -p:BaseIntermediateOutputPath=obj_oficina\`.
- Define `OFICINA` y embebe `Instalador/impresora.zip` (no está en git): drivers Ricoh + `instalar_impresora.ps1`, `instalar_twain.ps1`, `instalar_admin.ps1` de la carpeta local `Instalador_Impresora_CoWorking`.
- Ejecuta `instalar_admin.ps1` elevado (UAC). Instala el driver clásico **RICOH M 320F PCL 6 1.02 (v3, `driver\GXE6T.INF`, de z05019L16.exe)**: el V4 «PCL6 V4 Driver for Universal Print» imprimía 1 sola copia aunque se pidieran varias, así que sus colas pasan al v3 y el V4 se quita (también sus paquetes r4600.inf). Reutiliza driver e impresora si ya existen, y luego deja «Impresora CoWorking» predeterminada para el usuario actual (`SetDefaultPrinter` + `LegacyDefaultPrinterMode=1`).

## Conceptos clave

- **Páginas** = `List<ProcessedImage> _paginas` en `VentanaPrincipal`.
  - `ProcessedImage` tiene conteo de referencias: `Clone()` es barato y `Dispose()` libera. Al reemplazar
    una página, disponer la vieja.
  - Diccionarios por página: usan `ReferenceEqualityComparer`.
- **Deshacer de páginas**: `Instantanea()` antes de cambiar `_paginas`, y `Deshacer()`.
  - El deshacer de anotaciones es aparte (`CapaAnotaciones`). `Deshacer()` prueba primero el visor.
- **Anotaciones**: coordenadas **normalizadas 0..1** de la página.
  - Se «estampan» (`AplanarAnotaciones`) antes de cualquier operación de página y al guardar.
  - Estampar re-importa la imagen vía `Motor.DesdeImagen`, porque `ScanningContext.CreateProcessedImage` es
    *internal* en NAPS2.
- **Filtros no destructivos**: `_filtradas` mapea página filtrada → (original, filtro). Cambiar de filtro parte
  del original.
- **Texto OCR** por página: `CapaAnotaciones.Texto`. Pedido perezosamente con el evento
  `visor.TextoNecesario` → `ReconocerPaginaVisible`. Se conserva al estampar si la página no tenía elementos.
- **Escaneo**: `EscanearOCancelar`.
  - Reintentos (3), con espera de hojas por eSCL y despertar por IPP Identify-Printer.
  - Con el TWAIN de Ricoh en dúplex, cambia a eSCL, porque el driver ignora el dúplex.
  - Si el escáner no tiene alimentador, cambia a vidrio.
  - Al final: orientación automática y el filtro de escaneo elegido.
  - Cada `ScanDevice` lleva su `Driver`: con «Red (todas)» se mezclan eSCL y WIA en una lista.
- **Visor**: caché de bitmaps por página (`_cacheVista`, ~30) y prelectura de vecinas.
  - El render reintenta si GDI+ dice «Bitmap region is already locked» (la misma imagen usada por otra tarea).

- **Guardar**: `GuardarPaginas` escribe sin diálogo en `CarpetaDestino()` (subcarpeta abierta en el escritorio
  si está dentro de la de guardado; si no, la de guardado). `Ajustes.CarpetaMigrada` fuerza una vez la carpeta
  nueva a quienes venían de versiones anteriores.

## Trampas conocidas (ya pasaron)

1. **Nunca mostrar ventanas en el escritorio del usuario al probar.** Para ver la UI:
   - construir el `Form` sin `Show()`, en `Location(-32000,-32000)`, y usar `DrawToBitmap` o invocar `OnPaint`
     por reflexión;
   - poner `Application.SetUnhandledExceptionMode(ThrowException)` y no bombear mensajes.
   Un programa de prueba que mostró un diálogo de error repetido molestó al usuario.
2. `LinearGradientBrush.WrapMode = WrapMode.Clamp` lanza «Parameter is not valid» (GDI+ no lo admite).
3. En pruebas fuera de la app, `.GetAwaiter().GetResult()` sobre métodos async que capturan el contexto de
   WinForms se bloquea. Usar `Task.Run(() => …).Result`.
4. Hay dos combos con nombre parecido: `cmbTamano` es el papel y `cmbTamEdicion` el tamaño de letra/trazo.
5. Los archivos usan **LF** y UTF-8 sin BOM con tildes. Al editar con scripts, cuidado con `\n` dentro de
   strings de C#: varias veces se convirtieron en saltos reales y rompieron la compilación.
6. **Ricoh M 320F**:
   - en reposo responde «alimentador vacío»; despertarla con IPP Identify-Printer en `http://IP:631/ipp/print`;
   - eSCL en `https://IP/eSCL` con certificado propio;
   - su TWAIN de 32 bits necesita `NAPS2.Worker.exe` (no publicar como single-file).
7. La búsqueda mDNS de eSCL es inestable. Por eso `BuscarEnRed` también prueba las IPs de los puertos TCP/IP de
   Windows (registro `HKLM\…\Standard TCP/IP Port\Ports`: el valor `IPAddress` puede venir **vacío** y la IP
   estar en `HostName`) y las IPs recordadas.
8. **Epson L355**: solo vidrio, sin eSCL (devuelve 500). Escanea por WSD una vez agregada a Windows.
9. `Motor`/`Filtros` corren fuera del hilo de UI; los controles solo se tocan en el hilo de UI (`BeginInvoke`).

## Cómo probar

- `cd EscanerPro && dotnet build`: debe dar 0 errores.
- Pruebas sin UI: un proyecto de consola aparte que haga `ProjectReference` a `EscanerPro.csproj` o enlace los
  `.cs`, y llame a `Motor`, `Filtros`, `OcrTexto`, etc.
- Mirar los resultados como PNG.
- Recorrido de pintado: crear `VentanaPrincipal` sin mostrar, recorrer todos los controles y llamar
  `OnPaint` en varios estados (escritorio, documento, ocupado, avisos). Tiene que dar 0 excepciones.

## Versiones y publicación

- La versión está en `<Version>` de `EscanerPro/EscanerPro.csproj` **y** de `Instalador/Instalador.csproj`
  (deben coincidir).
- `publicar.ps1 -Version X.Y.Z [-Notas "…"] [-Subir]`:
  1. actualiza ambas;
  2. compila;
  3. arma `dist/Instalar_EscanerPro_X.Y.Z.exe`;
  4. con `-Subir`, crea la release `vX.Y.Z` en GitHub con ese `.exe`.

  Las apps instaladas la detectan al abrir. Ver `docs/PUBLICAR.md`.
