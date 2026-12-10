<#
  Compila EscanerPro y su instalador. Con -Subir, además publica la release en GitHub
  (las apps instaladas la detectan al abrir y se actualizan).

  Ejemplos:
    .\publicar.ps1 -Version 1.0.1
    .\publicar.ps1 -Version 1.0.1 -Notas "Arreglos en el escaneo por red" -Subir
#>
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$Notas = "",
    [switch]$Subir
)
$ErrorActionPreference = 'Continue'   # los mensajes de git por stderr no son errores; se revisa $LASTEXITCODE
$raiz = $PSScriptRoot
$app = Join-Path $raiz 'EscanerPro'
$ins = Join-Path $raiz 'Instalador'
$dist = Join-Path $raiz 'dist'
$publicado = Join-Path $app 'publicar'

# 1. Versión en los dos proyectos
foreach ($p in (Join-Path $app 'EscanerPro.csproj'), (Join-Path $ins 'Instalador.csproj')) {
    $t = [IO.File]::ReadAllText($p)
    [IO.File]::WriteAllText($p, ($t -replace '<Version>[^<]*</Version>', "<Version>$Version</Version>"))
}

# 2. App (self-contained, carpeta con NAPS2.Worker.exe, tesseract y tessdata)
if (Test-Path $publicado) { Remove-Item $publicado -Recurse -Force }
dotnet publish (Join-Path $app 'EscanerPro.csproj') -c Release -r win-x64 --self-contained true -o $publicado -nologo -v q
if ($LASTEXITCODE) { throw "Falló la compilación de EscanerPro." }

# 3. Paquete e instalador
$zip = Join-Path $ins 'paquete.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($publicado, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$salida = Join-Path $ins 'salida'
dotnet publish (Join-Path $ins 'Instalador.csproj') -c Release -o $salida -nologo -v q
if ($LASTEXITCODE) { throw "Falló la compilación del instalador." }
New-Item -ItemType Directory -Force $dist | Out-Null
$exe = Join-Path $dist "Instalar_EscanerPro_$Version.exe"
Copy-Item (Join-Path $salida 'Instalar_EscanerPro.exe') $exe -Force
Write-Host "Instalador listo: $exe" -ForegroundColor Green

# 4. Release en GitHub
if ($Subir) {
    Push-Location $raiz
    try {
        git add -A
        git diff --cached --quiet
        if ($LASTEXITCODE) { git commit -m "Versión $Version" }
        git push
        if ($LASTEXITCODE) { throw "No se pudo subir a GitHub (git push)." }
        if (-not $Notas) { $Notas = "EscanerPro $Version" }
        gh release create "v$Version" $exe --title "EscanerPro $Version" --notes $Notas
        if ($LASTEXITCODE) { throw "No se pudo crear la release (¿ya existe v$Version?)." }
        Write-Host "Publicada: v$Version. Las apps instaladas la ofrecerán al abrir." -ForegroundColor Green
    }
    finally { Pop-Location }
}
