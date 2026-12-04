# Supermercado POS

Programa de punto de venta (POS) para supermercados, hecho en C# con .NET 10, para Windows 10/11.

Ya tiene el servidor, la base de datos, los productos, la **pantalla de venta de la caja** (lector de
código de barras, carrito, IVA, cobro en efectivo, tarjeta, Nequi, transferencia, crédito o pago mixto), **usuarios** (administrador y cajeros),
**turnos de caja con cierre y cuadre**, y el sistema de licencias por planes.
El inventario, los reportes, etc. se irán agregando encima de esto.

## Instalar en el supermercado (instalador)

Para un negocio no hace falta nada de lo que sigue (pasos 1 a 5, que son para programar): se usa el
instalador `AfinPOS-Instalador-<versión>.exe`. Trae todo adentro (.NET y PostgreSQL); la base de datos no pide
contraseña (el instalador genera una al azar).

1. En el **PC principal** (el que tiene los datos): ejecútelo y escoja **PC principal**. Instala la base de
   datos, el servidor y la caja. La base de datos y el servidor quedan como **servicios de Windows**: arrancan
   solos al prender el PC, aunque nadie haya iniciado sesión. Abre el puerto 5080 en el firewall solo para
   la red local. La primera vez pide el **administrador** (nombre, usuario y contraseña del dueño o encargado)
   y lo deja creado; en una actualización no lo pide. La contraseña no queda guardada en ningún archivo ni registro.
2. En cada **caja adicional**: ejecútelo, escoja **Caja adicional**, escriba el número de la caja y la IP del PC
   principal (en el PC principal: `cmd` → `ipconfig` → *Dirección IPv4*; conviene dejarla fija en el router).
3. Abra *Afin POS* (queda en el escritorio) e ingrese con el administrador. Si el instalador no alcanzó a
   crearlo, la caja del PC principal lo pide al abrir.

Dónde queda cada cosa en el PC principal:

| Qué | Dónde |
|---|---|
| Programas | `C:\Program Files\Afin POS` (Caja, Servidor, PostgreSQL) |
| Base de datos | `C:\ProgramData\SupermercadoPOS\BaseDeDatos` (PostgreSQL propio, puerto 5480, solo dentro del PC) |
| Conexión y contraseña generada | `C:\ProgramData\SupermercadoPOS\servidor.json` (solo administradores) |
| Copias de seguridad | `C:\ProgramData\SupermercadoPOS\Copias` |
| Licencia Local | `C:\ProgramData\SupermercadoPOS\licencia.lic` (se guarda al importar en Ajustes del programa) |
| Registro de la instalación | `C:\ProgramData\SupermercadoPOS\instalacion.log` |

- **Actualizar:** ejecute el instalador nuevo encima. Conserva la base de datos, la contraseña y la configuración.
- **Desinstalar** (Configuración → Aplicaciones): **Desinstalar y conservar los datos** deja la información lista
  para una reinstalación. **Desinstalar y borrar los datos** requiere otra confirmación. En el PC principal borra
  `C:\ProgramData\SupermercadoPOS`, que incluye la base y sus copias locales. Las copias guardadas en otras carpetas
  se conservan. En una caja adicional solo borra los ajustes de impresora y los usuarios recientes de esa caja.

**Fabricar el instalador** (en el PC de desarrollo, con PostgreSQL e Inno Setup 6 instalados —
`winget install JRSoftware.InnoSetup`):
```
powershell -ExecutionPolicy Bypass -File instalador\construir.ps1
```
Queda en `instalador\salida\`. La versión sale de `<Version>` en `Directory.Build.props`.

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
| `src/Supermercado.Contratos` | Lo que comparten servidor y cajas: datos de productos y ventas, cálculo del IVA, módulos, rutas. |
| `src/Supermercado.Licencias` | Verificación de licencias firmadas (qué módulos activa cada plan). |
| `herramientas/Supermercado.GeneradorLicencias` | Herramienta **solo para usted**, para crear licencias a sus clientes. |
| `tests/Supermercado.Licencias.Tests` | Pruebas automáticas del sistema de licencias. |
| `tests/Supermercado.Contratos.Tests` | Pruebas automáticas de los cálculos de la venta (IVA, totales, cambio), contraseñas y cuadre de caja. |
| `tests/Supermercado.Api.Tests` | Pruebas automáticas del servidor (cómo se guardan las contraseñas). |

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

La contraseña **no** se escribe en `appsettings.json` (ese archivo se sube a git). Cree el archivo
`src/Supermercado.Api/appsettings.Local.json` (git lo ignora) con la contraseña que puso al instalar
PostgreSQL:

```json
{
  "ConnectionStrings": {
    "Pos": "Host=localhost;Port=5432;Database=supermercado_pos;Username=postgres;Password=SU_CLAVE"
  }
}
```

También sirve la variable de entorno `ConnectionStrings__Pos`, que tiene prioridad sobre el archivo.

No tiene que crear la base de datos: el servidor la crea sola la primera vez que arranca.

### Recomendado en el PC del supermercado: un usuario propio para el programa

`postgres` es el superusuario: si alguien obtiene su contraseña puede hacer cualquier cosa. En la
instalación real cree un usuario solo para el programa (en pgAdmin → *Query Tool*, conectado como
`postgres`):

```sql
CREATE ROLE pos_app LOGIN PASSWORD 'una-clave-larga';
CREATE DATABASE supermercado_pos OWNER pos_app;
```

y use `Username=pos_app;Password=una-clave-larga` en `appsettings.Local.json`.

## 3. Arrancar el servidor

En VS Code abra una terminal (menú *Terminal → New Terminal*) y escriba:

```
cd src/Supermercado.Api
dotnet run
```

La primera vez tarda un poco porque descarga paquetes. Cuando vea
`Now listening on: http://[::]:5080` el servidor está listo. **Deje esa terminal abierta.**

Se abrirá el navegador en <http://localhost:5080/scalar>: es una página para probar la API.
Ya no hace falta para crear productos (se hace desde la caja con **F8**), pero sirve para revisar la API. También puede usar el archivo
`src/Supermercado.Api/Supermercado.Api.http` con la extensión *REST Client* de VS Code.

Para detener el servidor: `Ctrl + C` en esa terminal.

## 4. Arrancar la caja

Abra **otra** terminal (el botón `+` en el panel de terminal) y escriba:

```
cd src/Supermercado.Escritorio
dotnet run
```

Se abre la **pantalla de venta**. Todo se hace con el teclado; el lector de código de barras funciona
como un teclado que escribe el código y presiona Enter, así que no hay que configurar nada.
Los importes usan pesos colombianos y se escriben con el formato `800.000,25` en todas las cajas.

| Tecla | Qué hace |
|---|---|
| Pasar el lector, o escribir el código + **Enter** | Agrega 1 unidad. Si el producto ya está en la lista, le suma 1. |
| `3*código` + **Enter** | Agrega 3 unidades. Para productos por peso: `0,5*código` (medio kilo). |
| **F2** | Buscar un producto por nombre (Enter para agregarlo, Esc para volver). |
| **↑ ↓** | Escoger un producto de la lista. |
| **F3** | Cambiar la cantidad del producto escogido. |
| **F4** | Aplicar un descuento al producto escogido. |
| **Supr** | Quitar el producto escogido. |
| **F12** | Cobrar (ver abajo *Medios de pago*). Al terminar elija Con recibo o Sin recibo. |
| **F8** | Administrar productos: crear, modificar, desactivar (ver abajo). |
| **Esc** | Cancelar la venta (pide confirmación). |

A la derecha se ven el total, el subtotal sin IVA y el IVA separado por tarifa (19 %, 5 %).

### Medios de pago

Al presionar **F12** sale la ventana de cobro con una casilla por medio de pago: **Efectivo**,
**Tarjeta** (débito/crédito), **Nequi**, **Transferencia** bancaria y **Crédito** (fiado). Registre los pagos por Daviplata como transferencia.

- **Todo en efectivo**: escriba cuánto le dieron (o déjelo vacío si pagó exacto) y elija cómo cobrar. Se muestra el cambio.
- **Tarjeta, Nequi o transferencia**. Presione **F2**, **F3** o **F4**, respectivamente, para asignar al medio el importe pendiente. Puede escribir un número de aprobación. Elija **Con recibo** o **Sin recibo** para cobrar.
- **Crédito (fiado)**. Presione **F5** para asignar el importe pendiente a crédito. La venta debe quedar a nombre de un cliente.
- **Pago mixto**: escriba en cada casilla cuánto paga con ese medio. Por ejemplo, total $50.000:
  F3 y escriba 20.000 en Nequi, y en Efectivo el billete que le dieron (50.000). La ventana va
  mostrando cuánto **falta** o el **cambio**.
- Solo el efectivo da cambio: tarjeta y transferencias no pueden sumar más que el total.

### Primer uso, ingreso y turnos

**La primera vez** que abre la caja (sin usuarios creados) sale la ventana **Crear el administrador**:
escriba su nombre, un usuario (por ejemplo `juan`) y una contraseña de mínimo 6 caracteres. No hay
ninguna contraseña "de fábrica". Esto solo se puede hacer desde la caja del PC principal.

Después, cada vez que se abre la caja:

1. **Ingresar** eligiendo el usuario de la lista y escribiendo la contraseña. Si la lista no está disponible,
   puede escribir el usuario en la misma casilla. Tras 5 contraseñas equivocadas la cuenta se bloquea 5 minutos.
2. **Abrir turno**: escriba la **base** (el dinero con el que empieza la caja). Si el cajero ya tenía un
   turno abierto en esa caja (por ejemplo, se cerró el programa), sigue en el mismo turno.
   En Usuarios (Ctrl+U), el permiso **Base inicial de caja** controla si un cajero puede definir el monto. Sin el permiso, un administrador puede autorizar la base para ese turno, o el cajero puede abrir con $0 si la caja está vacía.
3. Vender normalmente. Cada venta queda guardada con el cajero y el turno.

| Tecla | Qué hace |
|---|---|
| **F6** | **Cierre de caja**: cuente todo el efectivo (incluida la base, sin vouchers) y escríbalo. El programa muestra el resumen: ventas, total vendido, IVA, lo que entró por **otros medios** (tarjeta, Nequi, transferencias, para revisar contra el datáfono y las apps), lo que *debería haber* en efectivo (base + ventas en efectivo) y si la caja **cuadra, sobra o falta** dinero. Luego vuelve a la ventana de ingreso. |
| **F7** | Cambiar de usuario (salir). El turno **no** se cierra: el mismo cajero puede volver a ingresar y seguir. |
| **F8** | Administrar productos. **Solo administrador**: si quien está en la caja es cajero, sale una ventana para que un administrador escriba su usuario y contraseña (solo para esa vez). |
| **F11** | **Ventas del turno**: ver cada venta con sus productos, reimprimir cualquiera (F5) o **anularla** (Supr, ver abajo). |
| **F5** | **Reimprimir** el tiquete de la última venta de esta caja. |
| **F9** | **Retiros, gastos e ingresos** de dinero en el turno (ver abajo). |
| **Ctrl + R** | **Reportes**: ventas, ganancia, productos más vendidos, medios de pago, cajeros, IVA y cierres. Solo administrador. |
| **Ctrl + F10** | **Configuración**: datos del negocio para el tiquete e impresora de esta caja. Solo administrador, igual que F8. |
| **Ctrl + U** | Administrar usuarios (crear cajeros, cambiar rol, poner contraseña nueva, desactivar). Solo administrador, igual que F8. |

- **Roles:** *Cajero* vende y cierra su propio turno. *Administrador* además administra productos y
  usuarios, y puede cerrar el turno de cualquier cajero.
- Al crear un cajero, el administrador le pone una **contraseña temporal** (puede ser un PIN de 4 números);
  el cajero la debe cambiar la primera vez que ingresa. Si la olvida, el administrador le pone otra (Ctrl + U).
- **Un turno abierto por caja y por cajero.** Si otro cajero quiere usar una caja que tiene un turno abierto,
  primero hay que hacer el cierre de ese turno (el dueño del turno, o un administrador al ingresar).
- El cierre se hace **"a ciegas"**: el cajero cuenta el dinero sin ver cuánto debería haber, para que el
  conteo sea honesto. Los usuarios no se borran, se desactivan (quedan en las ventas y cierres).
- Un administrador puede **entrar sin turno** (Esc en "Abrir turno") para administrar productos y usuarios,
  pero no puede vender hasta abrir un turno con F6.
- Las ventas hechas antes de esta versión quedan sin cajero ni turno; no pasa nada.

### Administrar productos (F8)

Desde la pantalla de venta presione **F8**. La venta en curso no se pierde: al cerrar la ventana vuelve
tal como estaba (y si cambió algún precio, la venta se actualiza sola).

| Tecla | Qué hace |
|---|---|
| Escribir + **Enter** | Buscar por nombre o código. |
| **↑ ↓** y **Enter** | Escoger un producto y modificarlo (precio, costo, IVA, inventario...). |
| **F2** | Crear un producto nuevo. En el campo del código puede pasar el lector. |
| **F3** | **Inventario** del producto escogido (ver abajo). |
| **Supr** | Desactivar el producto (o volver a activarlo si ya estaba desactivado). |
| **F5** | Mostrar u ocultar los productos desactivados (salen en gris). |
| **F7** | **Importar desde Excel** (ver abajo). |
| **F6** | **Solo stock bajo**: los productos que llegaron a su mínimo, es decir, la lista de lo que hay que pedir (del más urgente al menos). |
| **Esc** | Volver a la caja. |

- **Producto que no existe:** si pasa por el lector un código que no está creado, la caja avisa. Presione
  **F8** y se abre el formulario con ese código ya escrito; al guardarlo se agrega solo a la venta.
- **Stock mínimo:** en el formulario del producto, al lado del inventario. Cuando el inventario llega a ese
  número, el producto sale **en rojo** con estado *Pedir*, aparece con **F6**, y al entrar a la caja el
  administrador ve un aviso con cuántos hay por pedir. 0 o vacío: no avisar.
- **Proveedor:** créelo desde **F8 → Más opciones → Proveedores** y selecciónelo en la ficha del producto.
  El aviso de stock muestra su nombre y el promedio diario vendido en los últimos 30 días, excluidas las ventas anuladas.
- Los productos **no se borran**, se desactivan: así no se pierde el historial de ventas.
- Si escribe un código que ya tiene otro producto, el programa avisa y no lo deja guardar.
- Precios: `2800`, `2.800` o `$ 2.800` sirven igual. Para centavos use coma: `2800,50`.
  Inventario: use coma para productos por peso, por ejemplo `12,5` (kg).
- Si el costo es mayor que el precio, o el precio es $ 0, el programa pregunta antes de guardar.

### Anular una venta (F11 → Supr)

Si el cliente se arrepiente o se cobró mal: **F11**, escoja la venta con las flechas y presione **Supr**.
Escriba el motivo y confirme. Si quien está en la caja es cajero, un administrador debe autorizar con su
usuario y contraseña.

- Los productos **vuelven al inventario** (queda en el historial como "Venta anulada").
- La venta **no cuenta en el cierre de caja**; el cierre muestra aparte cuántas se anularon.
- Devuelva el dinero al cliente (lo pagado con tarjeta, Nequi, etc. se devuelve por ese mismo medio).
- Solo se pueden anular ventas del **turno abierto**: un cierre ya cuadrado no se cambia.
- La venta no se borra: queda marcada como anulada, con la fecha, quién la anuló y el motivo.
  Se puede imprimir el comprobante (el tiquete sale con **\*\*\* ANULADA \*\*\***).

### Reportes (Ctrl + R)

Escoja las fechas (o un botón rápido: *Hoy, Ayer, Últimos 7 días, Este mes, Mes pasado, Este año*) y
presione **Enter**. Si quien está en la caja es cajero, un administrador debe autorizar.

| Pestaña | Qué muestra |
|---|---|
| **Resumen** | Total vendido, número de ventas, ticket promedio, **ganancia** y margen, costo, IVA, anuladas; y una tabla por día. |
| **Productos** | Los más vendidos (en pesos), con cantidad, ganancia y margen. Clic en un encabezado para ordenar. |
| **Medios de pago y cajeros** | Cuánto entró por efectivo, tarjeta, Nequi...; y cuánto vendió cada cajero. |
| **IVA** | Base e IVA por tarifa (19 %, 5 %, 0 %), de apoyo para la declaración. |
| **Cierres de caja** | Cada cierre con lo esperado, lo contado y si sobró o faltó. |

- **Ganancia = lo vendido sin IVA − costo.** El IVA que se cobra no es del negocio (se le paga a la DIAN), así
  que no cuenta como ganancia; el margen también se calcula sobre lo vendido sin IVA. Cada venta guarda el costo que tenía el producto en ese momento, así
  que cambiar el costo después no altera la ganancia de las ventas viejas. (En ventas hechas antes de esta
  versión se usa el costo actual del producto.) Mantenga el costo de los productos al día (F8).
- Las ventas **anuladas no suman**; se muestran aparte.
- **Exportar a Excel** (o **Ctrl + E**) guarda un archivo `.csv` que Excel abre directo, con todas las pestañas.
- Un reporte puede abarcar hasta un año.

### Retiros, gastos e ingresos de caja (F9)

Para el dinero que entra o sale de la caja sin ser una venta:

| Tecla | Tipo | Ejemplo | En el cuadre |
|---|---|---|---|
| **F2** | **Retiro** | Sacar plata para la caja fuerte o para consignar | Resta |
| **F3** | **Gasto** | Pagarle al proveedor, un domicilio, bolsas de basura | Resta |
| **F4** | **Ingreso** | Meter más sencillo para dar cambio | Suma |

Escriba el valor y el concepto y presione **Enter**. Lo debe autorizar un administrador (si quien está en
la caja es cajero, el administrador escribe su usuario y contraseña). Se abre el cajón y se puede imprimir un
comprobante con espacio para dos firmas (**F5** lo reimprime).

En el cierre: **efectivo esperado = base + ventas en efectivo + ingresos − retiros − gastos**. El resumen
del cierre (pantalla y tiquete) muestra cada uno por separado.

### Tiquete, impresora y datos del negocio (Ctrl + F10)

Presione **Ctrl + F10** para abrir Ajustes como administrador. Para el tiquete, use estas dos secciones.

**Datos del negocio** (iguales para todas las cajas, se guardan en el servidor): nombre, razón social,
NIT, dirección, ciudad, teléfono, renglones extra arriba (régimen, horario, WhatsApp...) y el mensaje
del final ("¡Gracias por su compra!"). Así sale el encabezado y el pie de cada tiquete.

**Ajustes del programa** (Ctrl + 5 dentro de Ajustes, para todas las cajas):

- **IVA:** la casilla *El negocio cobra IVA* viene marcada. Si el negocio **no es responsable de IVA**, desmárquela:
  el IVA desaparece de todo el programa (productos, búsqueda, venta, tiquete, cierre, reportes, Excel y la app del
  celular) y las ventas nuevas se guardan sin IVA. Los precios no cambian y cada producto conserva su tarifa, así que
  al volver a marcarla todo queda como antes. Las ventas viejas conservan su IVA.
- **Descuento máximo del cajero:** lo que un cajero puede descontar sin la clave de un administrador.

**Impresora de esta caja** (cada PC tiene la suya; se guarda en `C:\ProgramData\SupermercadoPOS\impresora.json`):

| Opción | Para qué |
|---|---|
| Impresora | Cualquier impresora térmica instalada en Windows. |
| Ancho del papel | **80 mm** = 48 letras (Epson TM-T20, TM-T88IV, TM-T88V...), **58 mm** = 32 letras (genéricas). "Otro" para casos raros (algunas de 80 mm usan 42). |
| Opción de recibo con Enter | Con recibo, elegir al cobrar o sin recibo. Los dos botones siguen disponibles cuando hay impresora. |
| Cortar el papel | Si la impresora tiene cuchilla. Las de 58 mm normalmente no: se rasga. |
| Abrir el cajón | El cajón monedero conectado a la impresora se abre al confirmar un cobro con o sin recibo. |
| Quitar tildes | Si en el tiquete salen símbolos raros en lugar de á, é, ñ (pasa con algunas genéricas). |
| Renglones al final | Papel en blanco al final para que el tiquete salga completo. |

Use **Imprimir prueba** para revisar: la fila de números debe ocupar todo el ancho sin partirse.

- **Instalar la impresora en Windows:** las Epson con su controlador oficial (*Epson Advanced Printer
  Driver / APD*). Las genéricas con el controlador que trae el fabricante o, si no tiene, con el de
  Windows **"Generic / Text Only"** en el puerto USB de la impresora.
- El programa le habla a la impresora en **ESC/POS**, el idioma que entienden casi todas las térmicas.
- Si la impresora falla al cobrar, la venta **sí queda guardada**: arregle la impresora y presione **F5**.
- Al hacer el cierre de caja (F6) pregunta si quiere imprimir el cierre.

### Importar productos desde Excel (F7 en Administrar productos)

Para cargar el catálogo inicial o **actualizar precios en lote**:

1. **Descargar mis productos** (para cambiar precios u otros datos): un Excel con todos sus productos activos.
   Edítelo y vuelva a importarlo; solo se actualizan los que cambiaron. La columna gris *Stock actual* es
   solo para ver. **Plantilla vacía** (para productos nuevos): las columnas *Código, Nombre, Precio, Costo,
   IVA, Mínimo* y una hoja de instrucciones. (También sirve un Excel propio o un .csv: las columnas se reconocen
   por el nombre, en cualquier orden, con o sin tildes.)
2. Llénelo, guárdelo y en el programa presione **Escoger archivo (F2)**.
3. Antes de guardar se ve la **vista previa**: en verde los que se **crean**, en azul los que se
   **actualizan** (con lo que cambia: *Precio: $2.800 → $3.000*), en gris los que ya están al día y en
   rojo los que tienen **error** (y por qué).
4. **Importar (Enter)**: se guarda todo junto. Las filas con error no se importan.

- Si el código **ya existe**, se actualiza lo que traiga la fila (nombre, precio, costo, IVA, mínimo);
  lo que esté vacío no se cambia, y **conserva su inventario actual**.
- Para productos **nuevos** son obligatorios el nombre, el precio y el IVA. **Empiezan con inventario 0**
  (puede que no lo manejen o no lo tengan aún), aunque el archivo traiga una columna de inventario.
- El inventario se registra después con **F3** (*Llegó mercancía* o *Conteo físico*).
- Hasta 20.000 productos por archivo. Los `.xls` viejos: ábralos en Excel y guárdelos como `.xlsx`.

### Inventario (F3 en Administrar productos)

Escoja un producto con las flechas y presione **F3**. Arriba se ve el inventario actual y abajo el
**historial** de todo lo que lo ha cambiado (inventario inicial, ventas, mercancía que llegó, ajustes).

| Tecla | Qué hace |
|---|---|
| **F2** | **Llegó mercancía**: escriba cuántas unidades llegaron; se suman. En la nota puede poner la factura. |
| **F3** | **Conteo físico**: escriba cuántas hay de verdad en el estante/bodega; el programa calcula la diferencia y corrige el inventario. |
| **F4** | **Daño o pérdida**: escriba cuántas se dañaron, vencieron o se perdieron; se restan. |
| **Enter** | Guardar. Mientras escribe, se muestra en cuánto quedará el inventario. |
| **Esc** | Volver a la lista de productos. |

- Los cambios se guardan como "sumar" o "restar", así no se pierden las ventas que las otras cajas
  hagan de ese producto al mismo tiempo. En el conteo físico, el programa lee el inventario justo antes de guardar.
- Solo el administrador puede hacerlo (igual que F8).

**Cómo funciona una venta por dentro:**
- Los precios de los productos **ya incluyen el IVA**; el programa "saca" el IVA de cada línea.
  El total de cada línea se redondea a pesos (importa en productos por peso).
- Al cobrar, el servidor vuelve a leer los precios de la base de datos (no confía en la caja), guarda la
  venta con sus productos y **descuenta el inventario**, todo junto: o se guarda todo, o nada.
- Si alguien cambió un precio mientras se hacía la venta, el servidor no deja cobrar un valor distinto
  al que vio el cliente: la caja actualiza los precios y avisa para cobrar otra vez.
- Si se cae la red justo al cobrar, se puede presionar F12 de nuevo sin miedo: la venta no queda repetida.
- El inventario **puede quedar negativo** (es mejor vender y luego corregir el inventario que dejar al
  cliente esperando). Se corrige con **F3 → Conteo físico** en Administrar productos.
- La venta guarda una copia del nombre, precio e IVA del producto en ese momento, así que si después
  cambia el precio, las ventas viejas no cambian.

> **¿Ya tenía la base de datos con productos?** No tiene que hacer nada: al arrancar el servidor
> crea solo las tablas nuevas (`ventas` y `ventas_detalle`) y sus productos se conservan.

## Copias de seguridad

El servidor saca solo una **copia completa de la base de datos** (productos, ventas, usuarios, cierres,
inventario...) **todos los días a las 10:00 p. m.** Si el PC estaba apagado a esa hora, la saca al
arrancar el servidor. Se guardan las **últimas 30** en `C:\ProgramData\SupermercadoPOS\Copias`
(archivos `supermercado_AAAAMMDD_HHMMSS.backup`); las más viejas se borran solas.

En la caja: **Ctrl + F10 → Copias de seguridad** muestra la última copia, la lista y el botón **Hacer copia ahora**
(úselo antes de cambios grandes, por ejemplo antes de actualizar el programa).

> **Importante:** una copia en el mismo computador no sirve si el disco se daña o roban el PC.
> Configure también una **carpeta extra** en una USB o en OneDrive / Google Drive.

**Todo se configura desde Ctrl + F10 → Copias de seguridad** (administrador): la carpeta (con **Examinar…** y
**Abrir carpeta**), la carpeta extra, la hora y cuántas copias guardar. Se aplica en el momento, sin
reiniciar, y queda guardado en `C:\ProgramData\SupermercadoPOS\respaldos.json`. Las carpetas son del
computador del servidor.

> ¿Por qué no en la carpeta del programa? Cuando el programa esté instalado, Windows no deja escribir en
> `C:\Program Files`, y al desinstalar o actualizar se borraría todo, copias incluidas.

También se puede configurar en `src/Supermercado.Api/appsettings.Local.json` (los ajustes de la caja tienen prioridad):

```json
{
  "ConnectionStrings": { "Pos": "..." },
  "Respaldos": {
    "CarpetaExtra": "C:\\Users\\SuUsuario\\OneDrive\\CopiasSupermercado",
    "HoraDiaria": "21:30",
    "Conservar": 30
  }
}
```

| Opción | Qué es |
|---|---|
| `Carpeta` | Dónde se guardan. Vacío: `C:\ProgramData\SupermercadoPOS\Copias`. |
| `CarpetaExtra` | Otra carpeta donde también se copia cada respaldo (USB, OneDrive, Google Drive). Si la USB no está conectada, la copia principal se guarda igual y Ajustes muestra un aviso. |
| `HoraDiaria` | Hora de la copia automática (24 horas: `"21:30"`). |
| `Conservar` | Cuántas copias guardar. |
| `RutaPgDump` | Solo si el programa no encuentra `pg_dump.exe` solo. Normalmente `C:\\Program Files\\PostgreSQL\\17\\bin\\pg_dump.exe`. |

### Restaurar una copia (si se dañó el PC o se borró información)

Lo normal: **Ctrl + F10 → Copias de seguridad → Restaurar** en la copia que quiere. Antes de restaurar se guarda
una copia de cómo está todo ahora (por si se arrepiente); las cajas deben volver a ingresar.

A mano (por ejemplo en un PC nuevo, sin el programa funcionando):

1. Si es un PC nuevo, instale PostgreSQL y el programa como en los pasos 1 y 2.
2. **Detenga el servidor** del supermercado (`Ctrl + C` en su terminal).
3. Abra `cmd` y vaya a la carpeta de PostgreSQL (cambie `17` por su versión):
   ```
   cd "C:\Program Files\PostgreSQL\17\bin"
   ```
4. Borre la base de datos actual (si existe) y restaure la copia (le pedirá la contraseña de `postgres`):
   ```
   dropdb -U postgres --if-exists supermercado_pos
   createdb -U postgres supermercado_pos
   pg_restore -U postgres -d supermercado_pos "C:\ProgramData\SupermercadoPOS\Copias\supermercado_20261201_220000.backup"
   ```
   (Use el nombre del archivo de la copia que quiere recuperar; la más reciente es la de fecha más alta.)
5. Arranque el servidor otra vez. Todo queda como estaba en el momento de esa copia.

> Si no está seguro, restaure primero en una base de prueba (`createdb -U postgres prueba_copia` y
> `pg_restore ... -d prueba_copia ...`) y revísela con pgAdmin antes de tocar la real.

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

## App de celular (Android)

La app **Afin POS** para celular muestra los **reportes** en el celular: lo vendido y la ganancia (hoy, ayer,
7 días, este mes, mes pasado), medios de pago, ventas por hora o por día, cajeros, lo más vendido, categorías y
los **cierres de caja** (si cuadró, faltó o sobró plata). Se actualiza deslizando hacia abajo.

- Elija su usuario en la lista y use la **misma contraseña de la caja**. El acceso a los reportes y a la edición
  de productos depende de los permisos de la cuenta. Las entradas, los conteos y las pérdidas se registran
  desde la ficha del producto, en **Inventario**.
- Funciona con el celular conectado al **WiFi del negocio**: la primera vez pide la IP del PC principal
  (`cmd` → `ipconfig` → *Dirección IPv4*). Recuerda el servidor y la sesión.
- **Instalar:** pase el archivo `AfinPOS-Celular-<versión>.apk` al celular (WhatsApp, cable o Drive), ábralo y
  permita "instalar apps de orígenes desconocidos". Para actualizar, instale el nuevo encima.

**Fabricar el .apk** (en el PC de desarrollo). La primera vez instale las herramientas de Android:
```powershell
dotnet workload install maui-android     # como administrador
cd src\Supermercado.Movil
dotnet build -t:InstallAndroidDependencies -f net10.0-android `
  "-p:AndroidSdkDirectory=$env:LOCALAPPDATA\Android\Sdk" "-p:JavaSdkDirectory=$env:LOCALAPPDATA\Android\jdk" `
  -p:AcceptAndroidSDKLicenses=True
```
Luego, cada vez:
```powershell
dotnet publish src\Supermercado.Movil -c Release -f net10.0-android
# queda en src\Supermercado.Movil\bin\Release\net10.0-android\com.afinpos.movil-Signed.apk
```
La app no está en `Supermercado.sln` a propósito: así compilar y probar el resto no exige las herramientas
de Android.

---

## Licencias de Afin POS

El administrador puede consultar el vencimiento de la prueba o importar la licencia Local en **F10 → Ajustes del programa → Licencia**.

- **Prueba de 30 días.** Empieza con el primer uso de la caja y funciona sin internet. Afin POS guarda la fecha en PostgreSQL y en la carpeta de datos protegida de Windows. Reinstalar el programa conservando los datos mantiene la fecha original. Para que empiece una prueba nueva se tendrían que perder ambos registros, por ejemplo al desinstalar y borrar todos los datos del negocio.
- **Local.** Licencia permanente y firmada para el PC servidor del negocio. El administrador comparte el código de equipo que muestra la pantalla e importa el archivo `.lic` que emite Afin POS. Si se cambia el equipo servidor, hace falta emitir un archivo para el nuevo código.

Al vencer la prueba se pueden consultar los datos, hacer copias y cerrar turnos abiertos. Para abrir turnos y registrar ventas, una prueba activa requiere que la hora UTC de Windows alcance la última hora registrada. Afin POS actualiza la referencia en PostgreSQL y en el archivo local al iniciar el servidor con una prueba existente, consultar el estado y aceptar operaciones de caja.

### Preparar las claves de la licencia Local

1. Genere el par de claves con `dotnet run --project herramientas/Supermercado.GeneradorLicencias -- claves`.
2. Antes de fabricar el instalador, establezca `Valor` en `src/Supermercado.Api/Licenciamiento/ClavePublica.cs` con la clave pública generada. Para pruebas o instalaciones existentes puede usar `Licencia__ClaveLocal` o su equivalente en `servidor.json`.

La clave privada de **Local** se guarda en el equipo desde el que se emiten las licencias comerciales. Desde el directorio de trabajo de esa clave, use la ruta al proyecto y el código de equipo que le entregó el cliente.

```powershell
dotnet run --project C:\ruta\al\Supermercado\herramientas\Supermercado.GeneradorLicencias -- emitir --cliente "Supermercado La Esquina" --plan Local --equipo CODIGO --salida licencia.lic
```

El cliente importa el archivo y puede vender de inmediato. Guarde las claves privadas y sus copias fuera del repositorio y de los instaladores.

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
| GET | `/api/licencia/equipo` | Código del equipo servidor (administrador) |
| POST | `/api/licencia/local` | Importar un archivo firmado (administrador) |
| GET | `/api/sesion/estado` | Dice si ya hay usuarios (si no, la caja pide crear el administrador) |
| POST | `/api/sesion/administrador-inicial` | Crea el primer administrador (solo si no hay usuarios, solo desde el PC principal) |
| POST | `/api/sesion` | Ingresar: devuelve el *token* que la caja envía en cada petición (`Authorization: Bearer ...`) |
| DELETE | `/api/sesion` | Salir |
| POST | `/api/sesion/cambiar-clave` | Cambiar la contraseña propia |
| GET/POST/PUT | `/api/usuarios` | Listar, crear y modificar usuarios (solo administrador) |
| GET | `/api/turnos/actual?numeroCaja=1` | Turno abierto de la caja y del usuario |
| POST | `/api/turnos` | Abrir turno con la base |
| POST | `/api/turnos/{id}/cerrar` | Cerrar turno con el efectivo contado; devuelve el cuadre |
| GET | `/api/turnos/{id}` · `/api/turnos?fecha=2026-11-30` | Un turno · turnos de un día (solo administrador) |
| GET/POST | `/api/turnos/{id}/movimientos` | Retiros, gastos e ingresos del turno. Registrar: `{ "tipo": "Gasto", "valor": 35000, "concepto": "..." }`, solo administrador y turno abierto |
| GET | `/api/reportes/ventas?desde=2026-12-01&hasta=2026-12-31` | Reporte de ventas, ganancia, productos, medios de pago, cajeros e IVA (solo administrador) |
| GET | `/api/reportes/cierres?desde=...&hasta=...` | Cierres de caja del periodo (solo administrador) |
| GET/POST | `/api/respaldos` | Estado de las copias de seguridad · sacar una copia ahora (solo administrador) |
| GET/PUT | `/api/negocio` | Datos del negocio para el tiquete (cambiarlos: solo administrador) |

Todo, menos salud y el ingreso, requiere sesión. Crear, modificar y desactivar
productos necesita un administrador.

| GET | `/api/productos?buscar=arroz` | Lista productos activos (busca por nombre o código) |
| GET | `/api/productos/{id}` | Un producto |
| GET | `/api/productos/codigo/{codigo}` | Busca por código de barras (para el lector) |
| POST | `/api/productos` | Crea un producto |
| PUT | `/api/productos/{id}` | Modifica un producto. El inventario solo cambia en la diferencia entre `StockAnterior` y `Stock` (no se pierden las ventas hechas mientras se editaba); si `Version` no coincide responde 409 |
| DELETE | `/api/productos/{id}` | Desactiva un producto (no se borra, para no perder el historial) |
| POST | `/api/productos/{id}/ajustes-stock` | Suma o resta inventario: `{ "cantidad": 12, "tipo": "Compra", "nota": "Factura 123" }` (tipo `Compra` o `Ajuste`) |
| GET | `/api/productos/{id}/movimientos` | Historial de inventario del producto (ventas, compras, ajustes) |
| POST | `/api/ventas` | Registra una venta (con uno o varios pagos) y descuenta el inventario |
| GET | `/api/ventas/{id}` | Una venta con sus productos y el desglose de IVA |
| GET | `/api/ventas?fecha=2026-11-30&numeroCaja=1` | Ventas de un día (hoy si no se indica), opcionalmente de una caja. Con `?turnoId=5`: las de ese turno |
| POST | `/api/ventas/{id}/anular` | Anula una venta del turno abierto: `{ "motivo": "..." }`. Devuelve el inventario. Solo administrador |

## Pendiente / próximos pasos

- Devoluciones de ventas de turnos ya cerrados.
- Pantalla para ver cierres anteriores (por ahora: `GET /api/turnos?fecha=...`).
- **Facturación electrónica DIAN:** no está implementada. Ya existe el módulo
  `FacturacionElectronica` en las licencias y cada producto guarda su `PorcentajeIva`.
- App de celular, siguientes fases: productos con la cámara (escanear, crear, cambiar precio, existencias),
  inventario (conteo, recibir mercancía, por agotarse), ver desde fuera del negocio y exigir el módulo
  `AppMovil` de la licencia.
