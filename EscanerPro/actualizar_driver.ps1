param(
    [Parameter(Mandatory)][string]$Paquete,   # z05019L16.exe descargado de support.ricoh.com
    [Parameter(Mandatory)][string]$Log
)
# Lo ejecuta EscanerPro elevado (aviso de Windows). Cambia las impresoras que usan el driver V4
# "PCL6 V4 Driver for Universal Print" (imprime 1 sola copia aunque se pidan varias) al driver clasico
# oficial "RICOH M 320F PCL 6" 1.02 y quita el V4. La ultima linea del registro es "FIN <codigo>".
$ErrorActionPreference = 'Stop'
$DriverName = 'RICOH M 320F PCL 6'
$DriverV4 = 'PCL6 V4 Driver for Universal Print'
function Escribir([string]$s) { Add-Content -LiteralPath $Log -Value $s -Encoding UTF8 }

$codigo = 0
try {
    # 1. El paquete debe venir firmado por Ricoh.
    $firma = Get-AuthenticodeSignature -LiteralPath $Paquete
    if ($firma.Status -ne 'Valid' -or $firma.SignerCertificate.Subject -notmatch 'RICOH COMPANY') {
        throw "El driver descargado no tiene una firma valida de Ricoh ($($firma.Status))."
    }
    Escribir "Firma de Ricoh verificada."

    if (-not (Get-PrinterDriver -Name $DriverName -ErrorAction SilentlyContinue)) {
        # 2. Extraer (es un ZIP autoextraible) e instalar.
        $dir = Join-Path ([IO.Path]::GetTempPath()) ('RicohPCL6_' + [guid]::NewGuid().ToString('N').Substring(0, 8))
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($Paquete, $dir)
        $inf = Get-ChildItem -LiteralPath $dir -Recurse -Filter 'GXE6T.INF' | Select-Object -First 1
        if (-not $inf) { throw "El paquete descargado no contiene GXE6T.INF." }
        Escribir "Instalando el driver $DriverName..."
        $out = & pnputil.exe /add-driver "$($inf.FullName)" /install 2>&1
        if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 259 -and $LASTEXITCODE -ne 3010) {
            Escribir ($out | Out-String)
            throw "pnputil devolvio codigo $LASTEXITCODE"
        }
        Add-PrinterDriver -Name $DriverName
        Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue
    } else {
        Escribir "El driver $DriverName ya estaba instalado."
    }

    # 3. Las impresoras con el V4 pasan al v3.
    foreach ($p in @(Get-Printer | Where-Object { $_.DriverName -eq $DriverV4 })) {
        try {
            Set-Printer -Name $p.Name -DriverName $DriverName
            Escribir "'$($p.Name)' ahora usa $DriverName."
        } catch {
            Escribir "AVISO: no se pudo cambiar '$($p.Name)': $($_.Exception.Message)"
            $codigo = 2
        }
    }

    # 4. Quitar el V4 si ya nadie lo usa (y sus paquetes r4600.inf del almacen).
    if ((Get-PrinterDriver -Name $DriverV4 -ErrorAction SilentlyContinue) -and
        @(Get-Printer | Where-Object { $_.DriverName -eq $DriverV4 }).Count -eq 0) {
        Escribir "Quitando el driver V4 anterior..."
        try { Remove-PrinterDriver -Name $DriverV4 -RemoveFromDriverStore -ErrorAction Stop }
        catch {
            try {
                Restart-Service Spooler -Force
                Start-Sleep -Seconds 3
                Remove-PrinterDriver -Name $DriverV4 -RemoveFromDriverStore -ErrorAction Stop
            } catch { Escribir "AVISO: el driver V4 no se pudo quitar (no afecta la impresion)." }
        }
    }
    try {
        foreach ($h in @(Get-WindowsDriver -Online -ErrorAction Stop | Where-Object { $_.OriginalFileName -like '*\r4600.inf' })) {
            & pnputil.exe /delete-driver $h.Driver /uninstall 2>&1 | Out-Null
        }
    } catch { }
    Escribir "Driver de impresion actualizado."
}
catch {
    Escribir "ERROR: $($_.Exception.Message)"
    $codigo = 1
}
Escribir "FIN $codigo"
exit $codigo
