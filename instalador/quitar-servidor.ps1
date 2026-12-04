<#
.SYNOPSIS
    Retira los servicios de Afin POS y, si el usuario lo confirmó, borra los datos de esta instalación.
#>
param(
    [switch] $Servidor,
    [switch] $BorrarDatos
)

$ErrorActionPreference = 'Stop'

function Quitar-Servicios {
    foreach ($nombre in 'AfinPOS-Servidor', 'AfinPOS-BaseDeDatos') {
        $servicio = Get-Service -Name $nombre -ErrorAction SilentlyContinue
        if (-not $servicio) { continue }

        Stop-Service -InputObject $servicio
        $servicio.WaitForStatus([ServiceProcess.ServiceControllerStatus]::Stopped, [TimeSpan]::FromSeconds(30))
        & sc.exe delete $nombre | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "No se pudo quitar el servicio $nombre (código $LASTEXITCODE)." }
    }
    & netsh.exe advfirewall firewall delete rule name='Afin POS - Servidor' | Out-Null
}

function Confirmar-RutaLocal([IO.FileSystemInfo] $Elemento) {
    if ($Elemento.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Se encontró un punto de reanálisis en $($Elemento.FullName)."
    }
}

function Quitar-DatosLocales([string] $CarpetaComun, [bool] $EsServidor) {
    $rutaEsperada = [IO.Path]::GetFullPath((Join-Path $CarpetaComun 'SupermercadoPOS'))
    $raiz = Get-Item -LiteralPath $rutaEsperada -Force -ErrorAction SilentlyContinue
    if (-not $raiz) { return }
    if (-not $raiz.PSIsContainer -or $raiz.FullName -ne $rutaEsperada) {
        throw 'La carpeta de datos de Afin POS no coincide con la ruta esperada.'
    }
    Confirmar-RutaLocal $raiz

    if (-not $EsServidor) {
        $archivosCaja = foreach ($nombre in 'impresora.json', 'usuarios-recientes.json') {
            $archivo = Get-Item -LiteralPath (Join-Path $rutaEsperada $nombre) -Force -ErrorAction SilentlyContinue
            if ($archivo) {
                if ($archivo.PSIsContainer) { throw "Se esperaba un archivo para $nombre." }
                Confirmar-RutaLocal $archivo
                $archivo
            }
        }
        foreach ($archivo in $archivosCaja) { Remove-Item -LiteralPath $archivo.FullName -Force }
        return
    }

    # Revisar cada nivel sin seguir enlaces antes de borrar la carpeta de datos completa.
    $pendientes = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pendientes.Push($raiz)
    while ($pendientes.Count -gt 0) {
        $directorio = $pendientes.Pop()
        foreach ($elemento in Get-ChildItem -LiteralPath $directorio.FullName -Force) {
            Confirmar-RutaLocal $elemento
            if ($elemento.PSIsContainer) { $pendientes.Push($elemento) }
        }
    }
    Remove-Item -LiteralPath $rutaEsperada -Recurse -Force
}

$codigoError = 1
try {
    if ($Servidor) { Quitar-Servicios }
    if ($BorrarDatos) {
        $codigoError = 2
        $carpetaComun = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonApplicationData)
        if (-not [IO.Path]::IsPathRooted($carpetaComun)) { throw 'No se encontró la carpeta de datos compartidos de Windows.' }
        Quitar-DatosLocales -CarpetaComun $carpetaComun -EsServidor ([bool] $Servidor)
    }
    exit 0
}
catch {
    Write-Error -ErrorRecord $_ -ErrorAction Continue
    exit $codigoError
}
