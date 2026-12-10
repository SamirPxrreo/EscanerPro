# AGENTS.md: EscanerPro

App de escaneo para Windows (WinForms, .NET 10, NAPS2.Sdk). El usuario habla **español**: responde en español y
mantén el código, los comentarios y la interfaz en español.

**Antes de cambiar algo, lee [docs/CONTEXTO_IA.md](docs/CONTEXTO_IA.md)**: arquitectura, conceptos y trampas
conocidas.

## Comandos

```powershell
cd EscanerPro; dotnet build                    # la única verificación: 0 errores
.\publicar.ps1 -Version X.Y.Z                  # genera dist/Instalar_EscanerPro_X.Y.Z.exe
.\publicar.ps1 -Version X.Y.Z -Notas "…" -Subir # además crea la release en GitHub (actualiza a los usuarios)
```

No hay tests automáticos. Se prueba con proyectos de consola aparte (ver CONTEXTO_IA.md → «Cómo probar»).

## Reglas

- **Nunca abras ventanas de prueba en el escritorio del usuario.** Dibuja fuera de pantalla (`DrawToBitmap` /
  `OnPaint`) y guarda PNG.
- Archivos en UTF-8 sin BOM con finales **LF**. Conserva las tildes.
- La versión vive en los dos `.csproj` (`EscanerPro` e `Instalador`); `publicar.ps1` los sincroniza.
- No subas `bin/`, `obj/`, `publicar*/`, `dist/` ni `Instalador/paquete.zip` (ya están en `.gitignore`).
- Para que una versión llegue a los usuarios hay que publicar una release `vX.Y.Z` con el instalador
  ([docs/PUBLICAR.md](docs/PUBLICAR.md)).
