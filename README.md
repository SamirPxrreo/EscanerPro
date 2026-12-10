# EscanerPro

Aplicación de escaneo **gratuita** para Windows 10/11: una alternativa a PaperPort con escaneo por red sin drivers,
editor de PDF, OCR, filtros tipo CamScanner y actualizaciones automáticas.

**[⬇ Descargar la última versión](https://github.com/SamirPxrreo/EscanerPro/releases/latest)**: baja
`Instalar_EscanerPro_X.Y.Z.exe` y ejecútalo. No pide permisos de administrador ni necesita instalar .NET.

> Windows SmartScreen puede avisar «aplicación no reconocida» porque el instalador no está firmado:
> «Más información» → «Ejecutar de todas formas».

## Qué hace

| | |
|---|---|
| **Escanear** | TWAIN, WIA o **Red (todas)**: encuentra las impresoras de la red (eSCL/AirScan, WSD) sin drivers del fabricante. Alimentador, dúplex o vidrio; despierta la impresora si está en reposo. |
| **Documento** | Todo en un solo PDF (**Unido**) o un PDF por hoja (**Por página**); separar por hoja en blanco o código de barras. |
| **Filtros** | Original · Auto · Sin sombras · Color mágico · Grises · B/N documento · Ahorro de tinta. Se aplican al escanear o después, sin acumularse. |
| **OCR** | PDF con texto buscable y copiable (español/inglés, sin internet). Seleccionar y copiar texto en el visor. |
| **Editar PDF** | Firmas e imágenes, texto, resaltado, lápiz, rectángulo, corrector y **Editar texto**: reescribe una línea con la misma letra, tamaño y color. |
| **Páginas** | Girar, recortar, enderezar, mejorar, reordenar, eliminar; Ctrl+Z para deshacer. |
| **Escritorio** | Carpetas y documentos con miniaturas, como PaperPort. |
| **Actualizaciones** | Al abrir, la app revisa si hay una versión nueva aquí en GitHub y se actualiza con un clic. |

Guía completa de uso: **[docs/FUNCIONAMIENTO.md](docs/FUNCIONAMIENTO.md)**.

## Para desarrolladores

- Requisitos: Windows 10/11 x64 y [.NET SDK 10](https://dotnet.microsoft.com/download).
- Compilar y probar: `cd EscanerPro` → `dotnet build`, o `dotnet run`.
- Publicar una versión nueva (instalador + release en GitHub): **[docs/PUBLICAR.md](docs/PUBLICAR.md)**.
- Arquitectura, decisiones y trampas conocidas, para personas u otras IA que vayan a modificar la app:
  **[docs/CONTEXTO_IA.md](docs/CONTEXTO_IA.md)** (también resumido en [AGENTS.md](AGENTS.md)).

```
EscanerPro/      la aplicación (WinForms, .NET 10, NAPS2.Sdk)
Instalador/      el instalador (un único .exe que lleva la app dentro)
docs/            documentación
publicar.ps1     compila todo y (opcional) crea la release en GitHub
```

## Licencias de terceros

Usa NAPS2.Sdk (LGPL 2.1), Tesseract y ZXing (Apache 2.0). Detalle en
[EscanerPro/LICENCIAS-TERCEROS.txt](EscanerPro/LICENCIAS-TERCEROS.txt).
