<#
.SYNOPSIS
    Lo corre el desinstalador: apaga y quita los servicios de Afin POS y la regla del firewall.

.DESCRIPTION
    NUNCA borra la información: la base de datos, las copias de seguridad y la configuración quedan en
    C:\ProgramData\SupermercadoPOS. Si se vuelve a instalar, el programa las encuentra y sigue con todo.
#>
$ErrorActionPreference = 'Continue'

$Registro = Join-Path $env:ProgramData 'SupermercadoPOS\instalacion.log'

function Escribir([string] $Mensaje) {
    $linea = "[{0:yyyy-MM-dd HH:mm:ss}] {1}" -f (Get-Date), $Mensaje
    Add-Content -Path $Registro -Value $linea -Encoding utf8 -ErrorAction SilentlyContinue
}

Escribir '=== Desinstalando Afin POS (los datos se conservan) ==='
foreach ($servicio in 'AfinPOS-Servidor', 'AfinPOS-BaseDeDatos') {
    if (Get-Service -Name $servicio -ErrorAction SilentlyContinue) {
        Stop-Service -Name $servicio -Force -ErrorAction SilentlyContinue
        & sc.exe delete $servicio | Out-Null
        Escribir "Servicio $servicio quitado."
    }
}
& netsh.exe advfirewall firewall delete rule name="Afin POS - Servidor" | Out-Null
Escribir 'Regla del firewall quitada. Los datos siguen en C:\ProgramData\SupermercadoPOS.'
exit 0
