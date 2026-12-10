# Cómo funciona EscanerPro (guía de uso)

## Pantallas

1. **Escritorio de documentos** (al abrir): muestra **solo la carpeta de guardado** (por defecto
   `Documentos\Escáner Pro`) y sus subcarpetas, con la miniatura de la primera página de cada documento. Doble clic abre un documento. Clic derecho sobre un documento: abrir, cambiar nombre (F2),
   duplicar, eliminar (a la papelera), ver en el Explorador.
2. **Documento**: miniaturas de las páginas en el centro y la página grande a la derecha, con la barra del editor
   encima. «Escritorio» vuelve atrás.

A la izquierda, en las dos pantallas, están las tarjetas de ajustes. Se recuerdan entre sesiones.

## Escanear

Tarjeta **Escáner**:
- **Tipo**:
  - **TWAIN**: el driver del fabricante.
  - **WIA**: el de Windows.
  - **Red (todas)**: junta todas las impresoras de red que pueden escanear:
    - las que se anuncian por eSCL/AirScan (por ejemplo Ricoh);
    - las impresoras con puerto TCP/IP en Windows, aunque no se anuncien;
    - las que se encontraron antes;
    - los escáneres WSD que Windows ya agregó (por ejemplo HP), marcados «· WSD».
- **Dispositivo**: el escáner. El botón ⟳ vuelve a buscar.
  - Si aparece «**· agregar a Windows**» (por ejemplo, una Epson nueva), elígelo y pulsa Escanear. La app lo
    agrega a Windows una sola vez, sin drivers, y queda listo.
- **Origen**: Vidrio, Alimentador o Alimentador dúplex. Si el escáner no tiene alimentador, la app cambia sola
  a Vidrio.

Tarjeta **Escaneo**:
- **Documento**: **Unido** (todas las hojas en un PDF, por defecto) o **Por página** (un PDF por hoja).
- Color/grises/B-N, resolución, tamaño de papel, brillo y contraste.

Tarjeta **Mejoras de imagen**:
- Quitar páginas en blanco.
- Enderezar páginas torcidas.
- Recortar bordes.
- Enderezar páginas al revés (con OCR).
- **Filtro** que se aplica solo a cada hoja escaneada.

Si la impresora está en reposo (pantalla apagada) y dice «sin hojas», la app la despierta por red y espera hasta
30 s. Si no reacciona, toca cualquier botón de la impresora.

**Escanear** desde el escritorio crea un documento nuevo; dentro de un documento, agrega páginas al final.

## Filtros (como CamScanner)

Botón **Filtros ▾** (barra superior, con un documento abierto). Muestra tu página con cada filtro:

| Filtro | Para qué |
|---|---|
| Original | La página tal como salió del escáner. |
| Auto | Corrige brillo, contraste y colores apagados. |
| Sin sombras | Fondo blanco parejo (quita sombras y papel amarillento) conservando los colores. |
| Color mágico | Fondo blanco, texto más negro, sellos y firmas más vivos. |
| Grises | Escala de grises con fondo blanco. |
| B/N documento | Blanco y negro puro; el archivo más liviano. |
| Ahorro de tinta | Fondo blanco y texto gris oscuro. |

- Se aplica a las páginas seleccionadas, o a todas si marcas «Aplicar a todas».
- Cambiar de filtro parte siempre de la imagen original, así que los efectos no se acumulan.
- Ctrl+Z deshace.

## Editar

Barra sobre la página:
- **Seleccionar**: mueve y redimensiona lo agregado. Las esquinas mantienen la proporción; con Shift, el tamaño
  es libre. Supr borra. Clic derecho abre más opciones.
- **Firma / imagen ▾**: inserta un PNG/JPG; el fondo blanco se vuelve transparente. Con clic derecho →
  «Guardar en Mis firmas» queda guardada para reutilizarla.
- **Texto**, **Resaltar**, **Lápiz**, **Rectángulo**, **Corrector** (tapa con blanco).
- **Seleccionar texto**: la primera vez la página se lee con OCR (unos 3 s). Después se arrastra para
  seleccionar, como en un lector de PDF:
  - Ctrl+C copia, doble clic selecciona una palabra, triple clic una línea y Ctrl+A toda la página.
- **Editar texto**: clic en una línea del documento → se reescribe con la misma letra (Arial o Times),
  tamaño y color. Vacía = borrar la línea. Enter acepta, Esc cancela.
- **Color**, **Tamaño**, **Quitar**.
- **Ventana aparte**: el editor en una ventana grande.
- **Otro programa**: abre el PDF en tu lector habitual.

Lo agregado sigue editable hasta guardar o hasta girar, recortar o mover páginas; entonces se «estampa» en la
página.

## Páginas

Botón **Página ▾** o clic derecho en una miniatura:
- girar, recortar, enderezar;
- mejorar automáticamente, brillo y contraste;
- grises, B/N, invertir colores, borrar bordes;
- mover y eliminar.

Ctrl+Z deshace.

## Guardar

Al pulsar **Guardar**, el documento se guarda automáticamente, sin preguntar, en la carpeta de guardado:
`Documentos\Escáner Pro` (o la subcarpeta abierta en el escritorio). Para elegir otra carpeta: botón
**Configuración** → «Cambiar carpeta…» («Usar la predeterminada» vuelve a `Documentos\Escáner Pro`). El escritorio
pasa a mostrar la carpeta nueva.

Tarjeta **Guardar como**:
- formato (PDF único, PDF por página, JPG, PNG);
- separar por hoja en blanco o código de barras;
- carpeta y nombre (`{fecha}`, `{hora}`);
- OCR (texto buscable), PDF/A y contraseña.

**Guardar** reemplaza el documento abierto; **Guardar copia** crea otro archivo.

## Actualizaciones

También se puede buscar a mano: **Configuración** → «Buscar actualizaciones ahora». Al abrir, EscanerPro consulta https://github.com/SamirPxrreo/EscanerPro/releases. Si hay una versión más nueva,
pregunta:
- **Sí**: la descarga, se cierra, se actualiza y se vuelve a abrir.
- **No**: avisará la próxima vez.
- **Cancelar**: no vuelve a avisar de esa versión.

Sin internet, no hace nada.

## Dónde guarda cosas

| Qué | Dónde |
|---|---|
| Programa | `%LOCALAPPDATA%\Programs\EscanerPro` |
| Ajustes | `%APPDATA%\EscanerPro\ajustes.json` (la contraseña de PDF nunca se guarda) |
| Firmas | `%APPDATA%\EscanerPro\Firmas` |
| Registro de errores | `%APPDATA%\EscanerPro\registro.log` |
| Escáneres de red recordados | `%APPDATA%\EscanerPro\escaneres_red.txt` |

Desinstalar: Configuración de Windows → Aplicaciones → EscanerPro. Los ajustes y las firmas quedan en `%APPDATA%`.
