<#
.SYNOPSIS
    Deja listo el PC principal: base de datos PostgreSQL y servidor de Afin POS como servicios de Windows.

.DESCRIPTION
    Lo corre el instalador (como administrador) al terminar de copiar los archivos. Se puede correr varias veces:
    - La primera vez crea la base de datos con una contraseña aleatoria y la guarda en
      C:\ProgramData\SupermercadoPOS\servidor.json (solo la leen el sistema y los administradores).
    - En una actualización encuentra la base de datos y la contraseña ya creadas y no las toca.
    Todo lo que hace queda en C:\ProgramData\SupermercadoPOS\instalacion.log.

.PARAMETER Instalacion
    Carpeta donde quedó instalado el programa (la que tiene PostgreSQL\ y Servidor\).

.PARAMETER Administrador
    Opcional. Archivo JSON temporal con el primer administrador ({ Nombre, NombreUsuario, Clave }) que escribió
    el instalador. Se crea en el servidor y el archivo se borra siempre, salga bien o mal.
    La contraseña nunca se escribe en el registro.

.NOTES
    Termina con 0 si todo quedó listo, 1 si el servidor no quedó listo y 2 si el servidor quedó listo pero no se
    pudo crear el administrador (la caja lo pedirá al abrir), o 3 si otro proceso usa el puerto del servidor.
#>
param(
    [Parameter(Mandatory)] [string] $Instalacion,
    [string] $Administrador
)

$ErrorActionPreference = 'Stop'

$Datos         = Join-Path $env:ProgramData 'SupermercadoPOS'
$BaseDeDatos   = Join-Path $Datos 'BaseDeDatos'
$Configuracion = Join-Path $Datos 'servidor.json'
$Registro      = Join-Path $Datos 'instalacion.log'
$Bin           = Join-Path $Instalacion 'PostgreSQL\bin'
$Api           = Join-Path $Instalacion 'Servidor\Supermercado.Api.exe'

# Puerto propio, para no chocar con otro PostgreSQL que ya tenga el PC.
$PuertoBaseDeDatos = 5480
$PuertoServidor    = 5080
$ServicioBase      = 'AfinPOS-BaseDeDatos'
$ServicioServidor  = 'AfinPOS-Servidor'
$ReglaFirewall     = 'Afin POS - Servidor'
$CuentaRed         = '*S-1-5-20' # NETWORK SERVICE: la cuenta con la que corre PostgreSQL

New-Item -ItemType Directory -Force $Datos | Out-Null

function Escribir([string] $Mensaje) {
    $linea = "[{0:yyyy-MM-dd HH:mm:ss}] {1}" -f (Get-Date), $Mensaje
    Add-Content -Path $Registro -Value $linea -Encoding utf8
    Write-Host $linea # a la pantalla, no como resultado: si no, se mezcla con lo que devuelven las funciones
}

function Ejecutar([string] $Programa, [string[]] $Argumentos) {
    $salida = & $Programa @Argumentos 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "$([IO.Path]::GetFileName($Programa)) falló (código $LASTEXITCODE): $($salida | Out-String)"
    }
    return $salida
}

function Test-Servicio([string] $Nombre) {
    return $null -ne (Get-Service -Name $Nombre -ErrorAction SilentlyContinue)
}

function Get-ProcesosPuertoServidor {
    Get-NetTCPConnection -State Listen | Where-Object LocalPort -eq $PuertoServidor |
        Select-Object -ExpandProperty OwningProcess -Unique
}

function Get-ProcesoServicioServidor {
    (Get-CimInstance Win32_Service -Filter "Name='$ServicioServidor'").ProcessId
}

function New-Clave {
    # 32 letras y números con el generador seguro del sistema.
    $letras = [char[]] 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789'
    $bytes = New-Object byte[] 32
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    return -join ($bytes | ForEach-Object { $letras[$_ % $letras.Length] })
}

function Protect-Archivo([string] $Ruta) {
    # Solo el sistema (el servicio del servidor) y los administradores pueden leerlo: tiene la contraseña.
    Ejecutar icacls.exe @($Ruta, '/inheritance:r', '/grant:r', '*S-1-5-18:F', '/grant:r', '*S-1-5-32-544:F') | Out-Null
}

function New-Administrador([string] $Archivo) {
    # Devuelve $true si el administrador quedó creado (o ya había usuarios). Nunca escribe la contraseña.
    try {
        $datos = Get-Content -LiteralPath $Archivo -Raw -Encoding UTF8 | ConvertFrom-Json
        $cuerpo = [Text.Encoding]::UTF8.GetBytes((@{
            nombre = $datos.Nombre; nombreUsuario = $datos.NombreUsuario; clave = $datos.Clave } | ConvertTo-Json -Compress))
        Invoke-RestMethod "http://127.0.0.1:$PuertoServidor/api/sesion/administrador-inicial" -Method Post -Body $cuerpo `
            -ContentType 'application/json; charset=utf-8' -TimeoutSec 30 -UseBasicParsing | Out-Null
        Escribir "Administrador '$($datos.NombreUsuario)' creado."
        return $true
    }
    catch {
        $codigo = $null
        if ($_.Exception.Response) { $codigo = [int]$_.Exception.Response.StatusCode }
        if ($codigo -eq 409) {
            Escribir 'El administrador no se creó porque la base de datos ya tenía usuarios (se ingresa con ellos).'
            return $true
        }
        Escribir "AVISO: no se pudo crear el administrador ($($_.Exception.Message)). La caja lo pedirá al abrir."
        return $false
    }
}

try {
    Escribir "=== Configurando el PC principal (instalado en $Instalacion) ==="

    $procesosPuerto = @(Get-ProcesosPuertoServidor)
    $procesoServicio = Get-ProcesoServicioServidor
    if ($procesosPuerto | Where-Object { $_ -ne $procesoServicio }) {
        Escribir "ERROR: otro programa usa el puerto $PuertoServidor (PID: $($procesosPuerto -join ', '))."
        exit 3
    }

    # ── 1. Carpeta de datos compartida: las cajas guardan ahí la impresora y los usuarios recientes.
    Ejecutar icacls.exe @($Datos, '/grant', '*S-1-5-32-545:(OI)(CI)M') | Out-Null
    $DatosLicencia = Join-Path $Datos 'DatosLicencia'
    New-Item -ItemType Directory -Path $DatosLicencia -Force | Out-Null
    Ejecutar icacls.exe @($DatosLicencia, '/inheritance:r', '/grant:r', '*S-1-5-18:(OI)(CI)F', '/grant:r', '*S-1-5-32-544:(OI)(CI)F') | Out-Null

    # ── 2. Base de datos: se crea solo la primera vez.
    if (Test-Path (Join-Path $BaseDeDatos 'PG_VERSION')) {
        Escribir "La base de datos ya existe en $BaseDeDatos; se conserva."
        if (-not (Test-Path $Configuracion)) {
            throw "Existe la base de datos pero falta $Configuracion (con su contraseña). Restáurelo desde una copia del PC o pida soporte."
        }
    }
    else {
        Escribir "Creando la base de datos en $BaseDeDatos..."
        $clave = New-Clave
        $archivoClave = Join-Path $env:TEMP ("afinpos_" + [Guid]::NewGuid().ToString('N') + '.txt')
        [IO.File]::WriteAllText($archivoClave, $clave)
        try {
            New-Item -ItemType Directory -Force $BaseDeDatos | Out-Null
            Ejecutar (Join-Path $Bin 'initdb.exe') @('-D', $BaseDeDatos, '-U', 'postgres', "--pwfile=$archivoClave",
                '--auth=scram-sha-256', '--encoding=UTF8') | Out-Null
        }
        finally {
            Remove-Item $archivoClave -Force -ErrorAction SilentlyContinue
        }

        # Solo escucha dentro de este PC: las cajas hablan con el servidor de Afin POS, nunca con la base directo.
        Add-Content -Path (Join-Path $BaseDeDatos 'postgresql.conf') -Encoding utf8 -Value @(
            '', '# --- Afin POS ---', "port = $PuertoBaseDeDatos", "listen_addresses = 'localhost'")
        Ejecutar icacls.exe @($BaseDeDatos, '/grant', "$($CuentaRed):(OI)(CI)F", '/T', '/Q') | Out-Null

        $config = [ordered]@{
            ConnectionStrings = [ordered]@{
                Pos = "Host=localhost;Port=$PuertoBaseDeDatos;Database=supermercado_pos;Username=postgres;Password=$clave"
            }
            Licencia  = [ordered]@{ Archivo = (Join-Path $Datos 'licencia.lic') }
            Respaldos = [ordered]@{ RutaPgDump = (Join-Path $Bin 'pg_dump.exe') }
        }
        [IO.File]::WriteAllText($Configuracion, ($config | ConvertTo-Json -Depth 3))
        Protect-Archivo $Configuracion
        Escribir "Base de datos creada (puerto $PuertoBaseDeDatos). Conexión guardada en $Configuracion."
    }

    # ── 3. Servicio de la base de datos (arranca solo al prender el PC).
    if (-not (Test-Servicio $ServicioBase)) {
        Ejecutar (Join-Path $Bin 'pg_ctl.exe') @('register', '-N', $ServicioBase, '-D', $BaseDeDatos, '-S', 'auto', '-w') | Out-Null
        Ejecutar sc.exe @('description', $ServicioBase, 'Base de datos de Afin POS (PostgreSQL).') | Out-Null
        Escribir "Servicio $ServicioBase creado."
    }
    Start-Service $ServicioBase
    Escribir "Servicio $ServicioBase encendido."

    # ── 4. Servicio del servidor de Afin POS (espera a la base de datos y se reinicia solo si se cae).
    if (-not (Test-Servicio $ServicioServidor)) {
        Ejecutar sc.exe @('create', $ServicioServidor, 'binPath=', "`"$Api`"", 'start=', 'auto',
            'DisplayName=', 'Afin POS - Servidor', 'depend=', $ServicioBase) | Out-Null
        Ejecutar sc.exe @('description', $ServicioServidor, 'Servidor de Afin POS: las cajas se conectan a él (puerto 5080).') | Out-Null
        Escribir "Servicio $ServicioServidor creado."
    }
    else {
        Ejecutar sc.exe @('config', $ServicioServidor, 'binPath=', "`"$Api`"") | Out-Null
    }
    Ejecutar sc.exe @('failure', $ServicioServidor, 'reset=', '86400', 'actions=', 'restart/5000/restart/10000/restart/30000') | Out-Null
    Start-Service $ServicioServidor
    Escribir "Servicio $ServicioServidor encendido."

    # ── 5. Firewall: las cajas de la red local pueden llegar al servidor (y nadie de afuera).
    & netsh.exe advfirewall firewall delete rule name="$ReglaFirewall" | Out-Null
    Ejecutar netsh.exe @('advfirewall', 'firewall', 'add', 'rule', "name=$ReglaFirewall", 'dir=in', 'action=allow',
        'protocol=TCP', "localport=$PuertoServidor", 'remoteip=localsubnet', 'profile=any') | Out-Null
    Escribir "Firewall: puerto $PuertoServidor abierto para la red local."

    # ── 6. Verificar que responde el servicio recién instalado. La primera vez crea las tablas.
    $listo = $false
    for ($i = 0; $i -lt 60 -and -not $listo; $i++) {
        $procesoServicio = Get-ProcesoServicioServidor
        $procesosPuerto = @(Get-ProcesosPuertoServidor)
        if ($procesosPuerto | Where-Object { $_ -ne $procesoServicio }) {
            Escribir "ERROR: otro programa usa el puerto $PuertoServidor (PID: $($procesosPuerto -join ', '))."
            exit 3
        }
        if (-not ($procesoServicio -and $procesosPuerto -contains $procesoServicio)) {
            Start-Sleep -Seconds 1
            continue
        }
        try {
            $respuesta = Invoke-WebRequest "http://127.0.0.1:$PuertoServidor/api/salud" -UseBasicParsing -TimeoutSec 2
            $listo = $respuesta.StatusCode -eq 200
        }
        catch { Start-Sleep -Seconds 1 }
    }
    if (-not $listo) {
        throw "El servidor no respondió en 60 segundos. Revise el Visor de eventos de Windows (Aplicación, origen $ServicioServidor)."
    }
    Escribir "Listo: el servidor responde en el puerto $PuertoServidor."

    # ── 7. Primer administrador (solo en una instalación nueva). Desde este mismo PC: el servidor solo lo acepta así.
    if ($Administrador) {
        if (-not (New-Administrador $Administrador)) {
            exit 2
        }
    }
    exit 0
}
catch {
    Escribir "ERROR: $($_.Exception.Message)"
    exit 1
}
finally {
    if ($Administrador -and (Test-Path -LiteralPath $Administrador)) {
        Remove-Item -LiteralPath $Administrador -Force -ErrorAction SilentlyContinue
    }
}
