# Publicar una versión nueva

Las apps instaladas revisan al abrir la **última release** de https://github.com/SamirPxrreo/EscanerPro/releases.
Si su número (`vX.Y.Z`) es mayor que el instalado y trae un asset `Instalar_EscanerPro_*.exe`, ofrecen actualizar.

## Pasos

Requisitos:
- .NET SDK 10;
- GitHub CLI (`gh`) con sesión iniciada (`gh auth login`) en una cuenta con permiso sobre el repo.

```powershell
# desde la carpeta raíz del repositorio
.\publicar.ps1 -Version 1.0.1 -Notas "Arreglos en el escaneo por red" -Subir
```

El script:
1. Pone `1.0.1` en `EscanerPro/EscanerPro.csproj` y `Instalador/Instalador.csproj`.
2. Publica la app (`dotnet publish`, self-contained win-x64) y la empaqueta en `Instalador/paquete.zip`.
3. Compila el instalador y lo deja en `dist/Instalar_EscanerPro_1.0.1.exe`.
4. Con `-Subir`:
   1. hace commit y push del cambio de versión;
   2. crea la etiqueta `v1.0.1`;
   3. crea la release en GitHub con el `.exe` adjunto y las notas.

Sin `-Subir` solo genera el instalador (sirve para probarlo antes).

## Reglas

- Las versiones solo suben (1.0.0 → 1.0.1 → 1.1.0 …). La app compara números, no fechas.
- No marcar la release como *pre-release* ni *draft*: esas no se ofrecen a los usuarios.
- El nombre del asset debe empezar por `Instalar_EscanerPro` y terminar en `.exe`.
- El repositorio debe ser **público**: la app consulta GitHub sin contraseña.
