# EscanerPro

> Documentación principal en la raíz del repositorio: [README](../README.md),
> [guía de uso](../docs/FUNCIONAMIENTO.md), [contexto técnico](../docs/CONTEXTO_IA.md) y
> [cómo publicar versiones](../docs/PUBLICAR.md). Este archivo detalla el código de la app.

App de escaneo **gratuita** para Windows (alternativa a PaperPort) construida sobre **NAPS2.Sdk**.
Una sola versión, con todas las funciones incluidas.
Su logo (un documento con un haz de escáner) está dibujado por código en `Logo.cs`: es el ícono de la app y el del encabezado.

## Funciones

- **Escáner:** TWAIN, WIA o red (eSCL). Encuentra sola la Ricoh "M 320 series LAN".
- **Escaneo:** vidrio, alimentador o dúplex · color, grises o B/N · 100–600 dpi · Carta, Oficio o A4 · brillo y contraste.
- **Mejoras de imagen:** quitar páginas en blanco, enderezar páginas torcidas, recortar bordes.
- **Texto (OCR):** PDF con texto buscable y copiable, en español, inglés o ambos (Tesseract, sin internet).
- **Guardar:** PDF en un solo documento o un PDF por página, JPG o PNG, calidad JPG, carpeta y nombre con `{fecha}`/`{hora}`.
- **Separar documentos:** escanea muchos de una vez con una hoja separadora entre ellos:
  - hoja en blanco, o
  - hoja con código de barras o QR (el texto del código pasa a ser el nombre del archivo).
- **PDF:** PDF/A para archivo y contraseña opcional para abrir.
- **Escritorio de documentos** (`Escritorio.cs`): árbol de carpetas y cuadrícula de documentos con la
  miniatura de su primera página (pila y número de páginas). Doble clic abre el documento. Clic derecho:
  abrir, cambiar nombre (F2), duplicar, eliminar a la papelera, ver en el Explorador.
- **Editor de documento:** miniaturas a la izquierda y la página a la derecha, en un visor propio que
  dibuja la imagen ya en memoria (instantáneo, con caché y páginas vecinas adelantadas): Ctrl+rueda zoom,
  doble clic ajusta al ancho, RePág/AvPág o rueda en el borde cambia de página. El OCR se prepara en
  segundo plano para que «Guardar» sea inmediato.
- **Editor de páginas** (`VisorPaginas.cs` + `Anotaciones.cs`): el visor es también un editor. Barra sobre la
  página: Seleccionar · Firma/imagen · Texto · Resaltar · Lápiz · Rectángulo · Corrector (tapar con blanco) ·
  Color · Tamaño · Quitar.
  - **Firma/imagen:** inserta un PNG/JPG (por ejemplo tu firma guardada); el fondo blanco se vuelve
    transparente solo. Se puede guardar en «Mis firmas» (`%APPDATA%\EscanerPro\Firmas`) para reutilizarla.
  - Cada elemento se mueve, se redimensiona con las manijas (las esquinas mantienen la proporción; con Shift,
    libre), se ajusta con las flechas (Shift = paso mayor), se borra con Supr y el texto se edita con doble clic.
    Clic derecho: eliminar, traer al frente, fondo transparente, guardar en mis firmas, color…
  - **Ctrl+Z** deshace los cambios de anotación de la página actual.
  - Los elementos siguen editables hasta guardar o hasta una operación de página (girar, recortar, mover,
    eliminar, herramientas); entonces se «estampan» en la imagen de la página.
  - Las páginas son imágenes, así que el texto existente no se edita directamente: usa **Corrector** y luego
    **Texto** para reemplazarlo.
  - **«Ventana aparte»** pasa el editor a su propia ventana grande (vuelve al cerrarla). **«Abrir en otro
    programa»** abre el PDF en el lector predeterminado (pregunta antes si guardar los cambios) para lo que
    EscanerPro no hace.
- **Escaneo con la impresora dormida:** si el alimentador figura vacío, se la despierta por red (IPP
  Identify-Printer) y se espera hasta 30 s a que detecte las hojas.
  - «Guardar» reemplaza el PDF abierto con los cambios; «Guardar copia» crea otro archivo.
  - Escanear desde el escritorio crea un documento nuevo; dentro de un documento agrega páginas.
- **Herramientas de página** (`Herramientas.cs`, botón «Página ▾» o clic derecho en una miniatura),
  sobre las páginas seleccionadas y con **Deshacer (Ctrl+Z)**:
  mejorar automáticamente · brillo, contraste y nitidez · enderezar automático o a mano ·
  girar 90°/180° · recortar a mano o al contenido · borrar bordes oscuros · escala de grises,
  blanco y negro · invertir colores · mover y eliminar.
- **Dúplex con la Ricoh:** su driver TWAIN ignora la orden de escanear a dos caras, así que con
  «Alimentador dúplex» la app escanea por red (eSCL) en la IP que tiene configurada el driver
  (`%LOCALAPPDATA%\twain_32\Ricoh\M320N\GXETTNCFG.ini`).
- **Páginas al revés:** después de escanear, lee cada página con Tesseract derecha y girada 180° y
  endereza las que vengan al revés (opción «Enderezar páginas al revés», activada por defecto; Ctrl+Z la deshace).
- La rueda del mouse sobre el panel de ajustes desplaza el panel; no cambia listas ni deslizadores.
- **Escaneo robusto:** si el escáner no responde o no entrega páginas, reintenta solo hasta 3 veces.
  Los errores quedan en `%APPDATA%\EscanerPro\registro.log`.
- Recuerda los ajustes en `%APPDATA%\EscanerPro\ajustes.json` (la contraseña nunca se guarda).

## Estructura

| Archivo | Qué hace |
|---|---|
| `Program.cs` | Punto de entrada. |
| `VentanaPrincipal.cs` | Interfaz y flujo escanear → revisar → guardar. |
| `Motor.cs` | NAPS2.Sdk: buscar escáneres, escanear, OCR, separar documentos, exportar. |
| `Escritorio.cs` | Escritorio de documentos (carpetas y miniaturas). |
| `Herramientas.cs` | Herramientas de página y sus ventanas (recortar, enderezar, ajustar). |
| `VisorPaginas.cs` | Visor/editor de páginas (zoom, navegación, barra de anotaciones, ventana aparte). |
| `Anotaciones.cs` | Elementos editables sobre la página: firma/imagen, texto, resaltado, lápiz, rectángulo, corrector. |
| `Logo.cs` | Dibuja el logo por código (cuadrado azul, hoja blanca con esquina doblada y haz verde azulado). |
| `EscanerPro.ico` | Ícono multitamaño (16–256) generado desde `Logo.cs`; es el `ApplicationIcon`. |
| `OcrTexto.cs` | OCR con cajas de palabras/líneas y estilo estimado (seleccionar y editar texto). |
| `Filtros.cs` | Filtros tipo CamScanner (Auto, Sin sombras, Color mágico, Grises, B/N, Ahorro de tinta). |
| `Tema.cs` / `Controles.cs` | Diseño: paleta, íconos, controles propios y animaciones. |
| `Actualizador.cs` | Busca versiones nuevas en GitHub Releases y descarga el instalador. |
| `Errores.cs` | Mensajes de error claros y registro. |
| `Ajustes.cs` | Preferencias del usuario. |
| `tessdata\` | Idiomas del OCR (español e inglés, versión "fast"). |

## Compilar

Requiere .NET SDK 10.

```powershell
dotnet build                     # desarrollo → bin\Debug\net10.0-windows\EscanerPro.exe
dotnet publish -c Release -r win-x64 --self-contained true -o publicar
```

`publicar\` funciona en cualquier Windows 10/11 de 64 bits sin instalar .NET. Debe conservar:
- `NAPS2.Worker.exe`: proceso de 32 bits para drivers TWAIN de 32 bits, como el de la Ricoh M 320.
- `_win64\tesseract.exe` y `tessdata\`: el OCR.

Para añadir otro idioma de OCR, copia su `.traineddata` (de tessdata_fast) a `tessdata\`
y agrégalo en `CodigosIdioma` y en `cmbIdioma`, en `VentanaPrincipal.cs`.

## Licencias

El proyecto usa NAPS2.Sdk bajo **LGPL 2.1** y Tesseract y ZXing bajo **Apache 2.0**.
Las DLL de NAPS2 se distribuyen separadas, por eso no se publica como "single-file".
Ver `LICENCIAS-TERCEROS.txt`.
