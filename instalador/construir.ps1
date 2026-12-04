<#
.SYNOPSIS
    Fabrica el instalador de Afin POS: instalador\salida\AfinPOS-Instalador-<versión>.exe

.DESCRIPTION
    1. Publica el servidor y la caja autónomos (traen .NET adentro: el PC del cliente no necesita instalar nada).
    2. Copia de este PC lo necesario de PostgreSQL (sin pgAdmin, documentación ni StackBuilder) y el instalador
       del runtime de Visual C++ que PostgreSQL necesita.
    3. Compila AfinPOS.iss con Inno Setup.

    Requisitos en el PC donde se fabrica: .NET SDK, PostgreSQL instalado y Inno Setup 6
    (winget install JRSoftware.InnoSetup).

.EXAMPLE
    .\instalador\construir.ps1
.EXAMPLE
    .\instalador\construir.ps1 -PostgreSQL 'C:\Program Files\PostgreSQL\18'
#>
param(
    # Carpeta de PostgreSQL de donde se toman los programas que van en el instalador.
    [string] $PostgreSQL = 'C:\Program Files\PostgreSQL\19',
    # Versión del instalador. Vacío: la de Directory.Build.props.
    [string] $Version = ''
)

$ErrorActionPreference = 'Stop'
$Raiz     = Split-Path $PSScriptRoot -Parent
$Salida   = Join-Path $PSScriptRoot 'salida'

function Revisar([string] $Paso) {
    if ($LASTEXITCODE -ne 0) { throw "$Paso falló (código $LASTEXITCODE)." }
}

if (-not $Version) {
    $Version = ([xml](Get-Content (Join-Path $Raiz 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
$Archivos = Join-Path $Salida "archivos-$Version"
if (Test-Path -LiteralPath $Archivos) {
    $Archivos += '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
}
$Iscc = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $Iscc) { throw 'No se encontró Inno Setup 6. Instálelo con: winget install JRSoftware.InnoSetup' }
if (-not (Test-Path (Join-Path $PostgreSQL 'bin\initdb.exe'))) { throw "No se encontró PostgreSQL en $PostgreSQL (use -PostgreSQL)." }

Write-Host "Fabricando el instalador de Afin POS $Version..." -ForegroundColor Cyan
New-Item -ItemType Directory -Force $Archivos | Out-Null

# ── 1. Programa: servidor y caja (la caja precompilada para que abra más rápido en PCs lentos).
Write-Host '1/3 Publicando el servidor y la caja...'
dotnet publish (Join-Path $Raiz 'src\Supermercado.Api') -c Release -r win-x64 --self-contained `
    -p:DebugType=none -o (Join-Path $Archivos 'Servidor') -v q -nologo
Revisar 'Publicar el servidor'
dotnet publish (Join-Path $Raiz 'src\Supermercado.Escritorio') -c Release -r win-x64 --self-contained `
    -p:PublishReadyToRun=true -p:DebugType=none -o (Join-Path $Archivos 'Caja') -v q -nologo
Revisar 'Publicar la caja'

# El config.json de desarrollo lo reemplaza el que escribe el instalador con los datos de cada caja.
Remove-Item (Join-Path $Archivos 'Caja\config.json') -ErrorAction SilentlyContinue
# Nunca debe salir la configuración de desarrollo (tiene la contraseña de la base de este PC).
foreach ($prohibido in 'appsettings.Local.json', 'appsettings.Development.json', 'licencia.lic') {
    if (Test-Path (Join-Path $Archivos "Servidor\$prohibido")) { throw "El servidor publicado trae ${prohibido}: no se puede distribuir." }
}

# ── 2. PostgreSQL mínimo + runtime de Visual C++.
Write-Host "2/3 Copiando PostgreSQL desde $PostgreSQL..."
$destinoPg = Join-Path $Archivos 'PostgreSQL'
New-Item -ItemType Directory -Force $destinoPg | Out-Null
# bin sin StackBuilder (y sus librerías wx*); lib sin las .lib de compilar; share completo.
robocopy (Join-Path $PostgreSQL 'bin') (Join-Path $destinoPg 'bin') /E /NFL /NDL /NJH /NJS /NP `
    /XF stackbuilder.exe 'wx*.dll' '*.pdb' | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'No se pudo copiar PostgreSQL\bin.' }
robocopy (Join-Path $PostgreSQL 'lib') (Join-Path $destinoPg 'lib') /E /NFL /NDL /NJH /NJS /NP /XF '*.lib' '*.a' '*.pdb' /XD pgxs pkgconfig | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'No se pudo copiar PostgreSQL\lib.' }
robocopy (Join-Path $PostgreSQL 'share') (Join-Path $destinoPg 'share') /E /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'No se pudo copiar PostgreSQL\share.' }
$global:LASTEXITCODE = 0
Copy-Item (Join-Path $PostgreSQL 'server_license.txt') $destinoPg -ErrorAction SilentlyContinue
Copy-Item (Join-Path $PostgreSQL 'installer\vcredist_x64.exe') (Join-Path $Archivos 'vcredist_x64.exe')

# ── 3. Instalador.
Write-Host '3/3 Compilando el instalador con Inno Setup...'
& $Iscc /Q "/DVersion=$Version" "/DArchivos=$Archivos" (Join-Path $PSScriptRoot 'AfinPOS.iss')
Revisar 'Inno Setup'

$instalador = Join-Path $Salida "AfinPOS-Instalador-$Version.exe"
$tamano = [math]::Round((Get-Item $instalador).Length / 1MB)
Write-Host "Listo: $instalador ($tamano MB)" -ForegroundColor Green
Write-Host "Ejecutables publicados: $Archivos"
