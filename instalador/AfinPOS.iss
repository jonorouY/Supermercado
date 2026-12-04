; Instalador de Afin POS (Inno Setup 6). No se compila a mano: use construir.ps1, que primero publica el
; programa y prepara PostgreSQL en una carpeta de salida.
;
; Dos formas de instalar:
;   - PC principal: base de datos (PostgreSQL incluido), servidor (servicio de Windows) y caja.
;   - Caja adicional: solo la caja; pregunta la IP del PC principal.
; La desinstalación conserva los datos por defecto y ofrece borrarlos con confirmación.

#ifndef Version
  #define Version "1.0.0"
#endif
#ifndef Archivos
  #define Archivos "salida\archivos"
#endif
#define Caja "Supermercado.Escritorio.exe"

[Setup]
AppId={{6F3C9A52-2B7E-4D1A-9C35-8E0A4F1B7D21}
AppName=Afin POS
AppVersion={#Version}
AppVerName=Afin POS {#Version}
AppPublisher=Afin POS
DefaultDirName={autopf}\Afin POS
DefaultGroupName=Afin POS
DisableProgramGroupPage=yes
OutputDir=salida
OutputBaseFilename=AfinPOS-Instalador-{#Version}
SetupIconFile=..\src\Supermercado.Escritorio\Recursos\afin-pos.ico
UninstallDisplayIcon={app}\Caja\{#Caja}
UninstallDisplayName=Afin POS
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=yes

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Types]
Name: "principal"; Description: "PC principal (base de datos, servidor y caja)"
Name: "caja"; Description: "Caja adicional (se conecta al PC principal por la red)"

[Components]
Name: "servidor"; Description: "Servidor y base de datos"; Types: principal; Flags: fixed
Name: "caja"; Description: "Caja (programa de ventas)"; Types: principal caja; Flags: fixed

[Tasks]
Name: "escritorio"; Description: "Crear un acceso directo en el escritorio"

[Dirs]
; Las cajas guardan aquí la impresora y los usuarios recientes: todos los usuarios del PC pueden escribir.
Name: "{commonappdata}\SupermercadoPOS"; Permissions: users-modify; Flags: uninsneveruninstall

[Files]
Source: "{#Archivos}\Caja\*"; DestDir: "{app}\Caja"; Components: caja; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Archivos}\Servidor\*"; DestDir: "{app}\Servidor"; Components: servidor; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Archivos}\PostgreSQL\*"; DestDir: "{app}\PostgreSQL"; Components: servidor; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Archivos}\vcredist_x64.exe"; DestDir: "{tmp}"; Components: servidor; Flags: deleteafterinstall
Source: "configurar-servidor.ps1"; DestDir: "{app}\Instalacion"; Components: servidor; Flags: ignoreversion
Source: "quitar-servidor.ps1"; DestDir: "{app}\Instalacion"; Flags: ignoreversion

[Icons]
Name: "{group}\Afin POS"; Filename: "{app}\Caja\{#Caja}"; WorkingDir: "{app}\Caja"
Name: "{group}\Desinstalar Afin POS"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Afin POS"; Filename: "{app}\Caja\{#Caja}"; WorkingDir: "{app}\Caja"; Tasks: escritorio

[Run]
Filename: "{app}\Caja\{#Caja}"; Description: "Abrir Afin POS"; WorkingDir: "{app}\Caja"; Flags: nowait postinstall skipifsilent; Check: PuedeAbrirCaja

[UninstallDelete]
Type: files; Name: "{app}\Caja\config.json"

[Code]
var
  PaginaCaja: TInputQueryWizardPage;
  PaginaAdministrador: TInputQueryWizardPage;
  BaseDeDatosNueva: Boolean;
  ServidorListo: Boolean;
  DesinstalaServidor: Boolean;
  BorrarDatosAlDesinstalar: Boolean;

function EsPrincipal: Boolean;
begin
  Result := WizardIsComponentSelected('servidor');
end;

function PuedeAbrirCaja: Boolean;
begin
  Result := (not EsPrincipal) or ServidorListo;
end;

// Si ya existe la configuración del servidor, la base de datos ya fue creada (es una actualización): el
// administrador no se vuelve a pedir. Si aun así no tuviera usuarios, la caja lo pide al abrir.
function YaInstalado: Boolean;
begin
  Result := FileExists(ExpandConstant('{commonappdata}\SupermercadoPOS\servidor.json'));
end;

function PedirAdministrador: Boolean;
begin
  Result := EsPrincipal and BaseDeDatosNueva;
end;

// Texto para un archivo JSON: con comillas y sin romperse si el nombre lleva " o \.
function TextoJson(Valor: String): String;
begin
  StringChangeEx(Valor, '\', '\\', True);
  StringChangeEx(Valor, '"', '\"', True);
  Result := '"' + Valor + '"';
end;

// Las mismas reglas de la caja y del servidor (Supermercado.Contratos/Usuarios/Claves.cs y GuardarUsuarioDto.cs).
function RevisarAdministrador: String;
var
  Nombre, Usuario, Clave: String;
begin
  Result := '';
  Nombre := Trim(PaginaAdministrador.Values[0]);
  Usuario := Lowercase(Trim(PaginaAdministrador.Values[1]));
  Clave := PaginaAdministrador.Values[2];
  if Nombre = '' then
    Result := 'Escriba el nombre de la persona.'
  else if Length(Nombre) > 100 then
    Result := 'El nombre no puede tener más de 100 caracteres.'
  else if Usuario = '' then
    Result := 'Escriba el usuario con el que va a ingresar (por ejemplo: ana).'
  else if Length(Usuario) > 30 then
    Result := 'El usuario no puede tener más de 30 caracteres.'
  else if (Pos(' ', Usuario) > 0) or (Pos(#9, Usuario) > 0) then
    Result := 'El usuario no puede tener espacios. Ejemplo: ana o ana.perez'
  else if Length(Clave) < 6 then
    Result := 'La contraseña del administrador debe tener mínimo 6 caracteres.'
  else if Length(Clave) > 100 then
    Result := 'La contraseña no puede tener más de 100 caracteres.'
  else if Trim(Clave) <> Clave then
    Result := 'La contraseña no puede empezar ni terminar con espacios.'
  else if Clave <> PaginaAdministrador.Values[3] then
    Result := 'Las dos contraseñas no son iguales. Escríbalas de nuevo.';
end;

procedure InitializeWizard;
begin
  BaseDeDatosNueva := not YaInstalado;
  PaginaCaja := CreateInputQueryPage(wpSelectComponents,
    'Datos de esta caja', 'Cómo se identifica esta caja y dónde está el servidor.',
    'Cada caja del negocio lleva un número distinto (el PC principal suele ser la caja 1).');
  PaginaCaja.Add('Número de esta caja:', False);
  PaginaCaja.Add('IP del PC principal (por ejemplo 192.168.1.10):', False);
  PaginaCaja.Values[0] := GetPreviousData('NumeroCaja', '1');
  PaginaCaja.Values[1] := GetPreviousData('IpServidor', '');

  PaginaAdministrador := CreateInputQueryPage(PaginaCaja.ID,
    'Administrador', 'El usuario del dueño o encargado del negocio.',
    'Con este usuario se ingresa a la caja por primera vez. Podrá administrar productos, crear los usuarios ' +
    'de los cajeros y cerrar cualquier caja.' + #13#10 + 'Anote la contraseña en un lugar seguro.');
  PaginaAdministrador.Add('Nombre de la persona:', False);
  PaginaAdministrador.Add('Usuario (para ingresar, sin espacios):', False);
  PaginaAdministrador.Add('Contraseña (mínimo 6 caracteres):', True);
  PaginaAdministrador.Add('Repita la contraseña:', True);
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = PaginaAdministrador.ID) and (not PedirAdministrador);
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'NumeroCaja', PaginaCaja.Values[0]);
  SetPreviousData(PreviousDataKey, 'IpServidor', PaginaCaja.Values[1]);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = PaginaCaja.ID then
  begin
    // En el PC principal la caja habla con el servidor del mismo PC: no hace falta la IP.
    PaginaCaja.PromptLabels[1].Visible := not EsPrincipal;
    PaginaCaja.Edits[1].Visible := not EsPrincipal;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Numero: Integer;
  Error: String;
begin
  Result := True;
  if CurPageID = PaginaCaja.ID then
  begin
    Numero := StrToIntDef(Trim(PaginaCaja.Values[0]), 0);
    if (Numero < 1) or (Numero > 99) then
    begin
      MsgBox('Escriba el número de la caja: de 1 a 99.', mbError, MB_OK);
      Result := False;
    end
    else if (not EsPrincipal) and (Trim(PaginaCaja.Values[1]) = '') then
    begin
      MsgBox('Escriba la IP del PC principal. La ve en el PC principal con el comando ipconfig ' +
             '("Dirección IPv4"), por ejemplo 192.168.1.10.', mbError, MB_OK);
      Result := False;
    end;
  end
  else if CurPageID = PaginaAdministrador.ID then
  begin
    Error := RevisarAdministrador;
    if Error <> '' then
    begin
      MsgBox(Error, mbError, MB_OK);
      Result := False;
    end;
  end;
end;

function UrlServidor: String;
var
  Ip: String;
begin
  if EsPrincipal then
    Result := 'http://localhost:5080'
  else
  begin
    Ip := Trim(PaginaCaja.Values[1]);
    if Pos('http', Lowercase(Ip)) = 1 then
      Result := Ip
    else if Pos(':', Ip) > 0 then
      Result := 'http://' + Ip
    else
      Result := 'http://' + Ip + ':5080';
  end;
end;

// En una actualización, los servicios se apagan para poder reemplazar sus archivos.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Codigo: Integer;
begin
  Result := '';
  if EsPrincipal then
  begin
    Exec(ExpandConstant('{sys}\net.exe'), 'stop AfinPOS-Servidor', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
    Exec(ExpandConstant('{sys}\net.exe'), 'stop AfinPOS-BaseDeDatos', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
        '-NoProfile -Command "$ErrorActionPreference = ''Stop''; ' +
        'if ([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port -contains 5080) { exit 3 }"',
        '', SW_HIDE, ewWaitUntilTerminated, Codigo) then
      Codigo := 1;
    if Codigo = 3 then
      Result := 'Otro programa usa el puerto 5080. Cierre el servidor de desarrollo si está abierto y vuelva a intentar.'
    else if Codigo <> 0 then
      Result := 'No se pudo comprobar si el puerto 5080 está libre. Vuelva a ejecutar el instalador.';
  end;
end;

// El administrador va en un archivo temporal (y no en la línea de comandos, donde cualquiera vería la contraseña).
// configurar-servidor.ps1 lo borra apenas lo lee; además {tmp} se borra al terminar la instalación.
function GuardarAdministrador: String;
var
  Lineas: TArrayOfString;
begin
  Result := ExpandConstant('{tmp}\administrador.json');
  SetArrayLength(Lineas, 1);
  Lineas[0] := '{ "Nombre": ' + TextoJson(Trim(PaginaAdministrador.Values[0])) +
               ', "NombreUsuario": ' + TextoJson(Lowercase(Trim(PaginaAdministrador.Values[1]))) +
               ', "Clave": ' + TextoJson(PaginaAdministrador.Values[2]) + ' }';
  if not SaveStringsToUTF8File(Result, Lineas, False) then
    Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Codigo: Integer;
  Parametros, Administrador: String;
begin
  if CurStep <> ssPostInstall then
    Exit;

  SaveStringToFile(ExpandConstant('{app}\Caja\config.json'),
    '{' + #13#10 +
    '  "ServidorUrl": "' + UrlServidor + '",' + #13#10 +
    '  "NumeroCaja": ' + IntToStr(StrToInt(Trim(PaginaCaja.Values[0]))) + #13#10 +
    '}' + #13#10, False);

  if not EsPrincipal then
    Exit;

  WizardForm.StatusLabel.Caption := 'Instalando los componentes de Microsoft Visual C++...';
  Exec(ExpandConstant('{tmp}\vcredist_x64.exe'), '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, Codigo);

  Parametros := '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\Instalacion\configurar-servidor.ps1') +
                '" -Instalacion "' + ExpandConstant('{app}') + '"';
  if PedirAdministrador then
  begin
    Administrador := GuardarAdministrador;
    if Administrador <> '' then
      Parametros := Parametros + ' -Administrador "' + Administrador + '"';
  end;

  WizardForm.StatusLabel.Caption := 'Preparando la base de datos, el servidor y el administrador (puede tardar un minuto)...';
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Parametros,
      '', SW_HIDE, ewWaitUntilTerminated, Codigo) then
    Codigo := 1;
  ServidorListo := (Codigo = 0) or (Codigo = 2);
  if Codigo = 3 then
    MsgBox('Otro programa usa el puerto 5080. Si tiene abierto el servidor de desarrollo de Afin POS, ciérrelo ' +
           'y vuelva a ejecutar este instalador. Así la caja se conectará a la base de esta instalación.', mbError, MB_OK)
  else if not ServidorListo then
    MsgBox('No se pudo dejar listo el servidor. Los detalles están en' + #13#10 +
           ExpandConstant('{commonappdata}') + '\SupermercadoPOS\instalacion.log' + #13#10#13#10 +
           'Puede volver a correr el instalador para intentarlo de nuevo.', mbError, MB_OK)
  else if Codigo = 2 then
    MsgBox('El servidor quedó listo, pero no se pudo crear el administrador.' + #13#10#13#10 +
           'No pasa nada: al abrir Afin POS la caja le pedirá crearlo.', mbInformation, MB_OK);

  // Por si el script no alcanzó a borrarlo.
  if Administrador <> '' then
    DeleteFile(Administrador);
end;

function InitializeUninstall: Boolean;
var
  Opcion: Integer;
  Detalle: String;
begin
  Result := True;
  DesinstalaServidor := FileExists(ExpandConstant('{app}\Instalacion\configurar-servidor.ps1')) or
                        FileExists(ExpandConstant('{app}\Servidor\Supermercado.Api.exe'));
  if UninstallSilent then
    Exit;

  if DesinstalaServidor then
    Detalle := 'Borra de este equipo la base de datos con usuarios, ventas y turnos, las copias en la carpeta de Afin POS, la licencia y los ajustes.'
  else
    Detalle := 'Borra la configuración de impresora y los usuarios recientes de esta caja. La base del PC principal se conserva.';
  Opcion := TaskDialogMsgBox('¿Qué desea hacer con los datos de Afin POS?',
    'Conserve los datos si va a reinstalar. El borrado es permanente.', mbConfirmation, MB_YESNOCANCEL, [
      'Desinstalar y conservar los datos', 'Desinstalar y borrar los datos'#13#10 + Detalle], 0);
  case Opcion of
    IDYES: Result := True;
    IDNO:
      begin
        BorrarDatosAlDesinstalar := MsgBox(Detalle + #13#10#13#10 + '¿Confirma el borrado permanente?',
          mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
        Result := BorrarDatosAlDesinstalar;
      end;
  else
    Result := False;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Codigo: Integer;
  Parametros, Mensaje: String;
begin
  if (CurUninstallStep <> usUninstall) or (not DesinstalaServidor and not BorrarDatosAlDesinstalar) then
    Exit;

  Parametros := '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\Instalacion\quitar-servidor.ps1') + '"';
  if DesinstalaServidor then
    Parametros := Parametros + ' -Servidor';
  if BorrarDatosAlDesinstalar then
    Parametros := Parametros + ' -BorrarDatos';
  if Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Parametros,
      '', SW_HIDE, ewWaitUntilTerminated, Codigo) and (Codigo = 0) then
    Exit;

  Mensaje := 'No se completó la retirada de los servicios o el borrado de los datos de Afin POS.';
  Log(Mensaje);
  SuppressibleMsgBox(Mensaje, mbError, MB_OK, IDOK);
  Abort;
end;
