using Supermercado.Contratos.Licencias;
using Supermercado.Licencias;

// Herramienta para USTED (el vendedor del programa). No se entrega al cliente.
//
// Uso:
//   dotnet run -- claves
//   dotnet run -- emitir --cliente "Supermercado La 14" --plan Estandar --vence 2027-12-31 --cajas 3
//   dotnet run -- emitir --cliente "Tienda Don José" --modulos Productos,Ventas,Caja,Reportes
//   dotnet run -- ver licencia.lic

const string CarpetaClaves = "claves";
var rutaPrivada = Path.Combine(CarpetaClaves, "clave-privada.pem");
var rutaPublica = Path.Combine(CarpetaClaves, "clave-publica.txt");

if (args.Length == 0)
{
    MostrarAyuda();
    return 1;
}

try
{
    return args[0].ToLowerInvariant() switch
    {
        "claves" => CrearClaves(),
        "emitir" => Emitir(LeerOpciones(args[1..])),
        "ver" when args.Length > 1 => Ver(args[1]),
        _ => MostrarAyuda(),
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}

int CrearClaves()
{
    if (File.Exists(rutaPrivada))
    {
        Console.Error.WriteLine($"Ya existe {Path.GetFullPath(rutaPrivada)}.");
        Console.Error.WriteLine("Si crea claves nuevas, TODAS las licencias ya emitidas dejarán de funcionar.");
        Console.Error.WriteLine("Si de verdad quiere hacerlo, borre ese archivo primero.");
        return 1;
    }

    Directory.CreateDirectory(CarpetaClaves);
    var (privada, publica) = FirmaLicencias.CrearParDeClaves();
    File.WriteAllText(rutaPrivada, privada);
    File.WriteAllText(rutaPublica, publica);

    Console.WriteLine($"Clave privada guardada en: {Path.GetFullPath(rutaPrivada)}");
    Console.WriteLine("  -> Guárdela en un lugar seguro y haga copia de respaldo. NO la suba a GitHub.");
    Console.WriteLine();
    Console.WriteLine("Clave pública (cópiela en src/Supermercado.Api/Licenciamiento/ClavePublica.cs):");
    Console.WriteLine(publica);
    return 0;
}

int Emitir(Dictionary<string, string> opciones)
{
    if (!File.Exists(rutaPrivada))
        throw new InvalidOperationException($"No se encontró {rutaPrivada}. Ejecute primero: dotnet run -- claves");

    var cliente = opciones.GetValueOrDefault("cliente")
        ?? throw new ArgumentException("Falta --cliente \"Nombre del supermercado\"");
    var plan = opciones.GetValueOrDefault("plan") ?? "Personalizado";
    var idEquipo = opciones.GetValueOrDefault("equipo");
    if (string.Equals(plan, Planes.Prueba, StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("Afin POS inicia automáticamente la prueba de 30 días.");
    if (idEquipo is not null && !EquipoLicenciaDto.EsValido(idEquipo))
        throw new ArgumentException("El código de equipo debe tener 64 caracteres hexadecimales en minúsculas.");
    if (string.Equals(plan, Planes.Local, StringComparison.OrdinalIgnoreCase) &&
        (idEquipo is null || opciones.ContainsKey("vence") || opciones.ContainsKey("modulos")))
        throw new ArgumentException("El plan Local requiere --equipo y se emite sin --vence ni --modulos.");

    IReadOnlyList<Modulo> modulos;
    if (opciones.TryGetValue("modulos", out var lista))
    {
        modulos = lista.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(m => Enum.TryParse<Modulo>(m, ignoreCase: true, out var modulo)
                ? modulo
                : throw new ArgumentException($"Módulo desconocido: {m}. Válidos: {string.Join(", ", Enum.GetNames<Modulo>())}"))
            .Append(Modulo.Productos)
            .Distinct()
            .ToList();
    }
    else if (Planes.Predefinidos.TryGetValue(plan, out var delPlan))
    {
        modulos = delPlan;
    }
    else
    {
        throw new ArgumentException($"Use --plan ({string.Join(", ", Planes.Predefinidos.Keys)}) o --modulos A,B,C");
    }

    var datos = new DatosLicencia
    {
        Cliente = cliente,
        Nit = opciones.GetValueOrDefault("nit"),
        Plan = plan,
        Modulos = modulos,
        MaxCajas = opciones.TryGetValue("cajas", out var cajas) ? int.Parse(cajas) : 1,
        EmitidaEl = DateOnly.FromDateTime(DateTime.Today),
        IdEquipo = idEquipo,
        VenceEl = opciones.TryGetValue("vence", out var vence) ? DateOnly.ParseExact(vence, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null,
    };

    var salida = opciones.GetValueOrDefault("salida") ?? "licencia.lic";
    File.WriteAllText(salida, FirmaLicencias.Emitir(datos, File.ReadAllText(rutaPrivada)));

    Console.WriteLine($"Licencia creada: {Path.GetFullPath(salida)}");
    Imprimir(datos);
    Console.WriteLine();
    Console.WriteLine("Importe el archivo desde Ajustes del programa en Afin POS.");
    return 0;
}

int Ver(string ruta)
{
    var texto = File.ReadAllText(ruta);
    if (File.Exists(rutaPublica))
    {
        var resultado = FirmaLicencias.Verificar(texto, File.ReadAllText(rutaPublica).Trim(), DateOnly.FromDateTime(DateTime.Today));
        Console.WriteLine(resultado.Mensaje);
    }
    var datos = FirmaLicencias.LeerSinVerificar(texto);
    if (datos is not null)
        Imprimir(datos);
    return 0;
}

static void Imprimir(DatosLicencia datos)
{
    Console.WriteLine($"  Cliente:  {datos.Cliente}{(datos.Nit is null ? "" : $" (NIT {datos.Nit})")}");
    Console.WriteLine($"  Plan:     {datos.Plan}");
    Console.WriteLine($"  Módulos:  {string.Join(", ", datos.Modulos)}");
    Console.WriteLine($"  Cajas:    {datos.MaxCajas}");
    Console.WriteLine($"  Vence:    {(datos.VenceEl?.ToString("yyyy-MM-dd") ?? "no vence")}");
}

static Dictionary<string, string> LeerOpciones(string[] partes)
{
    var opciones = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < partes.Length; i++)
    {
        if (!partes[i].StartsWith("--"))
            throw new ArgumentException($"Opción no reconocida: {partes[i]}");
        if (i + 1 >= partes.Length)
            throw new ArgumentException($"Falta el valor de {partes[i]}");
        opciones[partes[i][2..]] = partes[++i];
    }
    return opciones;
}

static int MostrarAyuda()
{
    Console.WriteLine("""
        Generador de licencias - Supermercado POS

          dotnet run -- claves
              Crea su par de claves (solo una vez).

          dotnet run -- emitir --cliente "Nombre" --plan Local --equipo CODIGO [--salida licencia.lic]
              Crea una licencia permanente para el PC servidor.

          dotnet run -- emitir --cliente "Nombre" [--nit 900123456] [--plan Basico|Estandar|Premium]
                               [--modulos Productos,Ventas,...] [--cajas 3] [--vence 2027-12-31]
                               [--salida licencia.lic]
              Crea un archivo de licencia firmado.

          dotnet run -- ver licencia.lic
              Muestra lo que trae una licencia.
        """);
    return 1;
}
