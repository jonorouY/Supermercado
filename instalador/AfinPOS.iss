; Instalador de Afin POS (Inno Setup 6). No se compila a mano: use construir.ps1, que primero publica el
; programa y prepara PostgreSQL en salida\archivos\.
;
; Dos formas de instalar:
;   - PC principal: base de datos (PostgreSQL incluido), servidor (servicio de Windows) y caja.
;   - Caja adicional: solo la caja; pregunta la IP del PC principal.
; Los datos (base de datos, copias, configuración) quedan en C:\ProgramData\SupermercadoPOS y NUNCA se borran
; al desinstalar.

#ifndef Version
  #define Version "1.0.0"
#endif
#define Archivos "salida\archivos"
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
Source: "quitar-servidor.ps1"; DestDir: "{app}\Instalacion"; Components: servidor; Flags: ignoreversion

[Icons]
Name: "{group}\Afin POS"; Filename: "{app}\Caja\{#Caja}"; WorkingDir: "{app}\Caja"
Name: "{group}\Desinstalar Afin POS"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Afin POS"; Filename: "{app}\Caja\{#Caja}"; WorkingDir: "{app}\Caja"; Tasks: escritorio

[Run]
Filename: "{app}\Caja\{#Caja}"; Description: "Abrir Afin POS"; WorkingDir: "{app}\Caja"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; \
  Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Instalacion\quitar-servidor.ps1"""; \
  Components: servidor; Flags: runhidden waituntilterminated; RunOnceId: "QuitarServidor"

[UninstallDelete]
Type: files; Name: "{app}\Caja\config.json"

[Code]
var
  PaginaCaja: TInputQueryWizardPage;

function EsPrincipal: Boolean;
begin
  Result := WizardIsComponentSelected('servidor');
end;

procedure InitializeWizard;
begin
  PaginaCaja := CreateInputQueryPage(wpSelectComponents,
    'Datos de esta caja', 'Cómo se identifica esta caja y dónde está el servidor.',
    'Cada caja del negocio lleva un número distinto (el PC principal suele ser la caja 1).');
  PaginaCaja.Add('Número de esta caja:', False);
  PaginaCaja.Add('IP del PC principal (por ejemplo 192.168.1.10):', False);
  PaginaCaja.Values[0] := GetPreviousData('NumeroCaja', '1');
  PaginaCaja.Values[1] := GetPreviousData('IpServidor', '');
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
  Exec(ExpandConstant('{sys}\net.exe'), 'stop AfinPOS-Servidor', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
  Exec(ExpandConstant('{sys}\net.exe'), 'stop AfinPOS-BaseDeDatos', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Codigo: Integer;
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

  WizardForm.StatusLabel.Caption := 'Preparando la base de datos y el servidor (puede tardar un minuto)...';
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\Instalacion\configurar-servidor.ps1') +
      '" -Instalacion "' + ExpandConstant('{app}') + '"',
      '', SW_HIDE, ewWaitUntilTerminated, Codigo) or (Codigo <> 0) then
    MsgBox('No se pudo dejar listo el servidor. Los detalles están en' + #13#10 +
           ExpandConstant('{commonappdata}') + '\SupermercadoPOS\instalacion.log' + #13#10#13#10 +
           'Puede volver a correr el instalador para intentarlo de nuevo.', mbError, MB_OK);
end;
