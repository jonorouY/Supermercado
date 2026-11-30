# Supermercado POS

Programa de punto de venta (POS) para supermercados, hecho en C# con .NET 10, para Windows 10/11.

Esta es la **estructura base**: ya tiene el servidor, la base de datos, los productos, una ventana
que los lista y el sistema de licencias por planes. Las ventas, la caja, el inventario, etc. se irán
agregando encima de esto.

## ¿Cómo funciona?

```
 PC PRINCIPAL                                   PCs SECUNDARIAS (otras cajas)
┌───────────────────────────────────┐          ┌──────────────────────────┐
│  PostgreSQL (base de datos)       │          │  Supermercado.Escritorio │
│        ▲                          │   red    │  (caja)                  │
│        │                          │◄─────────┤                          │
│  Supermercado.Api (servidor)  ◄───┼──────────┤                          │
│        ▲  http://IP:5080          │   LAN    └──────────────────────────┘
│        │                          │
│  Supermercado.Escritorio (caja 1) │          Futuro: app de celular y
└───────────────────────────────────┘          versión en la nube usan la misma API
```

- **Solo el servidor toca la base de datos.** Las cajas le piden todo al servidor por la red.
  Por eso el día de mañana el servidor se puede subir a la nube, y la app de celular usará la misma API.
- Es liviano: el servidor y PostgreSQL funcionan bien en un i3 de 3ra generación con 4 GB de RAM.

### Carpetas

| Carpeta | Qué es |
|---|---|
| `src/Supermercado.Api` | El **servidor**. Corre en el PC principal. Guarda todo en PostgreSQL. |
| `src/Supermercado.Escritorio` | El programa de **caja** (ventanas WPF). Se instala en cada PC. |
| `src/Supermercado.Contratos` | Lo que comparten servidor y cajas: datos de productos, lista de módulos, rutas. |
| `src/Supermercado.Licencias` | Verificación de licencias firmadas (qué módulos activa cada plan). |
| `herramientas/Supermercado.GeneradorLicencias` | Herramienta **solo para usted**, para crear licencias a sus clientes. |
| `tests/Supermercado.Licencias.Tests` | Pruebas automáticas del sistema de licencias. |

---

## 1. Instalar lo necesario (una sola vez)

1. **.NET SDK 10 o más nuevo** (sirve también el 11). Para comprobarlo, abra una terminal y escriba:
   ```
   dotnet --version
   ```
   Debe salir un número que empiece por `10.` o mayor. El programa está hecho para .NET 10, pero
   corre sin problema si en el PC solo está instalado .NET 11.

2. **PostgreSQL** (la base de datos):
   - Descárguelo de <https://www.postgresql.org/download/windows/> (botón *Download the installer*).
     Sirve la versión 16 o más nueva.
   - Durante la instalación:
     - Deje marcados *PostgreSQL Server* y *pgAdmin* (pgAdmin sirve para ver los datos).
     - Le pedirá una **contraseña para el usuario `postgres`**. Anótela, la necesita en el paso 2.
     - Puerto: deje **5432**.
   - Al final no necesita instalar nada de "Stack Builder".

3. **Visual Studio Code** con la extensión **C# Dev Kit** (VS Code se la sugerirá al abrir la carpeta).
   > Si más adelante quiere diseñar ventanas arrastrando botones, *Visual Studio Community* (gratis)
   > tiene un diseñador visual para WPF. Para correr el programa VS Code es suficiente.

## 2. Configurar la contraseña de la base de datos

Abra `src/Supermercado.Api/appsettings.json` y cambie `CAMBIAR_CLAVE` por la contraseña que puso
al instalar PostgreSQL:

```json
"Pos": "Host=localhost;Port=5432;Database=supermercado_pos;Username=postgres;Password=SU_CLAVE"
```

No tiene que crear la base de datos: el servidor la crea sola la primera vez que arranca.

## 3. Arrancar el servidor

En VS Code abra una terminal (menú *Terminal → New Terminal*) y escriba:

```
cd src/Supermercado.Api
dotnet run
```

La primera vez tarda un poco porque descarga paquetes. Cuando vea
`Now listening on: http://0.0.0.0:5080` el servidor está listo. **Deje esa terminal abierta.**

Se abrirá el navegador en <http://localhost:5080/scalar>: es una página para probar la API.
Ahí puede crear productos de prueba (sección *Productos → POST*). También puede usar el archivo
`src/Supermercado.Api/Supermercado.Api.http` con la extensión *REST Client* de VS Code.

Para detener el servidor: `Ctrl + C` en esa terminal.

## 4. Arrancar la caja

Abra **otra** terminal (el botón `+` en el panel de terminal) y escriba:

```
cd src/Supermercado.Escritorio
dotnet run
```

Se abre la ventana con la lista de productos. Escriba en *Buscar* y presione Enter, o `F5` para recargar.

## 5. Usar varias cajas en la red (LAN)

1. En el **PC principal**, averigüe su IP: abra `cmd` y escriba `ipconfig`. Busque
   *Dirección IPv4*, por ejemplo `192.168.1.10`. Conviene que esa IP sea fija (se configura en el router).
2. En el PC principal, permita la conexión en el firewall de Windows. Abra `cmd` **como administrador** y escriba:
   ```
   netsh advfirewall firewall add rule name="Supermercado POS" dir=in action=allow protocol=TCP localport=5080
   ```
3. En cada **PC secundaria**, edite `config.json` (junto al programa de caja) y ponga la IP del PC principal:
   ```json
   {
     "ServidorUrl": "http://192.168.1.10:5080",
     "NumeroCaja": 2
   }
   ```

---

## Licencias y planes

Cada cliente recibe un archivo `licencia.lic` que dice qué **módulos** puede usar (Productos, Ventas,
Inventario, Reportes, Varias cajas, App móvil, Facturación electrónica...). El archivo va **firmado
digitalmente**: si alguien lo edita para darse más módulos, el programa lo detecta y lo rechaza.

Sin licencia (o con una vencida) el programa sigue funcionando con los módulos básicos:
Productos, Ventas y Caja, y una sola caja.

Los planes predefinidos están en `src/Supermercado.Licencias/Planes.cs` y los módulos en
`src/Supermercado.Contratos/Licencias/Modulo.cs`.

### Paso único: crear sus claves

```
cd herramientas/Supermercado.GeneradorLicencias
dotnet run -- claves
```

Esto crea la carpeta `claves/` con:
- `clave-privada.pem`: **la llave maestra para crear licencias.** Guárdela con copia de respaldo
  (USB, nube personal). No la suba a GitHub (ya está excluida en `.gitignore`). Si la pierde, tendrá
  que crear claves nuevas y volver a entregar todas las licencias.
- `clave-publica.txt`: copie ese texto dentro de `src/Supermercado.Api/Licenciamiento/ClavePublica.cs`:
  ```csharp
  public const string Valor = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE...";
  ```

### Crear una licencia para un cliente

```
cd herramientas/Supermercado.GeneradorLicencias
dotnet run -- emitir --cliente "Supermercado La Esquina" --nit 900123456 --plan Estandar --cajas 3 --vence 2027-12-31
```

O escogiendo los módulos uno por uno:

```
dotnet run -- emitir --cliente "Tienda Don José" --modulos Productos,Ventas,Caja,Reportes
```

Copie el `licencia.lic` generado en la carpeta del servidor (`src/Supermercado.Api` mientras desarrolla,
o junto a `Supermercado.Api.exe` cuando esté instalado). El servidor revisa la licencia cada hora,
así que no hace falta reiniciarlo. Para ver lo que trae una licencia: `dotnet run -- ver licencia.lic`.

### Bloquear una función según el plan (para programadores)

```csharp
app.MapGroup("/api/reportes").RequiereModulo(Modulo.Reportes);
```

Si la licencia no incluye ese módulo, el servidor responde *403 – Módulo no incluido en la licencia*.
Las cajas consultan `GET /api/licencia` para saber qué opciones mostrar.

---

## Comandos útiles

| Qué | Comando (desde la carpeta principal del proyecto) |
|---|---|
| Compilar todo | `dotnet build` |
| Correr las pruebas | `dotnet test` |
| Agregar un cambio a la base de datos | `dotnet tool restore` y luego `dotnet ef migrations add NombreDelCambio -p src/Supermercado.Api -o Datos/Migraciones` |

Las migraciones se aplican solas cuando arranca el servidor.

## API disponible

| Método | Ruta | Qué hace |
|---|---|---|
| GET | `/api/salud` | Responde si el servidor está encendido |
| GET | `/api/licencia` | Plan y módulos activos |
| GET | `/api/productos?buscar=arroz` | Lista productos activos (busca por nombre o código) |
| GET | `/api/productos/{id}` | Un producto |
| GET | `/api/productos/codigo/{codigo}` | Busca por código de barras (para el lector) |
| POST | `/api/productos` | Crea un producto |
| PUT | `/api/productos/{id}` | Modifica un producto |
| DELETE | `/api/productos/{id}` | Desactiva un producto (no se borra, para no perder el historial) |

## Pendiente / próximos pasos

- Ventas y caja (registrar ventas, medios de pago, cierre de caja).
- Formulario para crear y editar productos desde la caja.
- Usuarios y contraseñas (cajeros, administrador) y seguridad en la API.
- Instalar el servidor como *Servicio de Windows* para que arranque solo (ya está preparado).
- **Facturación electrónica DIAN:** no está implementada. Ya existe el módulo
  `FacturacionElectronica` en las licencias y cada producto guarda su `PorcentajeIva`.
- App de celular para actualizar productos (usará esta misma API).
