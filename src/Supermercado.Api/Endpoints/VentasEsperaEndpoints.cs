using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Supermercado.Api.Datos;
using Supermercado.Api.Dominio;
using Supermercado.Api.Licenciamiento;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Licencias;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Endpoints;

/// <summary>
/// Ventas en espera: el cajero deja la venta en curso guardada para atender a otro cliente y la retoma
/// después, desde esa u otra caja. Retomar = la caja la lee, arma el carrito y la borra; si otra caja la
/// borró primero, el borrado devuelve 404 y la segunda caja sabe que ya la tomaron.
/// </summary>
public static class VentasEsperaEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapVentasEnEspera(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.VentasEnEspera)
            .WithTags("Ventas en espera")
            .RequiereModulo(Modulo.Ventas)
            .RequireAuthorization();

        grupo.MapGet("/", Listar);
        grupo.MapPost("/", Guardar).RequiereLicenciaParaCambios();
        grupo.MapDelete("/{id:long}", Borrar);
    }

    /// <summary>Todas las ventas en espera (de la más antigua a la más reciente); con numeroCaja, solo las de esa caja.</summary>
    private static async Task<IResult> Listar(PosDbContext db, int? numeroCaja, CancellationToken ct)
    {
        var consulta = db.VentasEnEspera.AsNoTracking();
        if (numeroCaja is not null)
            consulta = consulta.Where(e => e.NumeroCaja == numeroCaja);

        var esperas = await consulta
            .OrderBy(e => e.CreadaEl)
            .Select(e => new { Fila = e, Cajero = e.Usuario!.Nombre })
            .ToListAsync(ct);

        var lineasPorVenta = esperas.ToDictionary(e => e.Fila.Id, e => LeerLineas(e.Fila.Lineas));
        var ids = lineasPorVenta.Values.SelectMany(l => l).Where(l => l.Comun is null).Select(l => l.ProductoId).Distinct().ToList();
        var productos = await db.Productos.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        return Results.Ok(esperas
            .Select(e => ADto(e.Fila, e.Cajero, lineasPorVenta[e.Fila.Id], productos))
            .ToList());
    }

    private static async Task<IResult> Guardar(GuardarVentaEnEsperaDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        if (!yo.Puede(Permiso.Descuentos) && datos.Lineas.Any(l => l.Comun is not null)
            && await VentasEndpoints.AdministradorQueAutorizaAsync(db, datos.TokenAutorizacion, reloj.GetUtcNow(), ct) is null)
            return VentasEndpoints.ComunSinAutorizacion();

        var ids = datos.Lineas.Where(l => l.Comun is null).Select(l => l.ProductoId).Distinct().ToList();
        var productos = await db.Productos.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);
        if (ids.FirstOrDefault(id => !productos.ContainsKey(id)) is var faltante and > 0)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(datos.Lineas)] = [$"El producto {faltante} no existe."],
            });

        var fila = new VentaEnEspera
        {
            NumeroCaja = datos.NumeroCaja,
            UsuarioId = yo.UsuarioId(),
            Nota = string.IsNullOrWhiteSpace(datos.Nota) ? null : datos.Nota.Trim(),
            CreadaEl = reloj.GetUtcNow(),
            Lineas = JsonSerializer.Serialize(datos.Lineas, Json),
            // Un cliente que ya no existe no se guarda (la venta sigue, sin cliente).
            ClienteId = datos.ClienteId is { } clienteId && await db.Clientes.AnyAsync(c => c.Id == clienteId, ct)
                ? clienteId
                : null,
        };
        db.VentasEnEspera.Add(fila);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (fila.ClienteId is not null
            && ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.ForeignKeyViolation })
        {
            // Borraron el cliente justo ahora: la venta se guarda igual, sin cliente.
            fila.ClienteId = null;
            await db.SaveChangesAsync(ct);
        }

        var cajero = await db.Usuarios.Where(u => u.Id == fila.UsuarioId).Select(u => u.Nombre).FirstAsync(ct);
        return Results.Created($"{Rutas.VentasEnEspera}/{fila.Id}", ADto(fila, cajero, datos.Lineas, productos));
    }

    /// <summary>Se borra al retomarla o descartarla. 404 si ya no existe (otra caja la tomó).</summary>
    private static async Task<IResult> Borrar(long id, PosDbContext db, CancellationToken ct)
    {
        var borradas = await db.VentasEnEspera.Where(e => e.Id == id).ExecuteDeleteAsync(ct);
        return borradas == 0 ? Results.NotFound() : Results.NoContent();
    }

    private static IReadOnlyList<LineaVentaDto> LeerLineas(string json) =>
        JsonSerializer.Deserialize<List<LineaVentaDto>>(json, Json) ?? [];

    private static VentaEnEsperaDto ADto(VentaEnEspera e, string cajero, IReadOnlyList<LineaVentaDto> lineas,
        IReadOnlyDictionary<int, Producto> productos)
    {
        // Total con los precios de hoy, para que el cajero reconozca la venta en la lista.
        var total = 0m;
        foreach (var linea in lineas)
        {
            var precio = linea.Comun?.Precio ?? productos.GetValueOrDefault(linea.ProductoId)?.PrecioVenta;
            if (precio is null)
                continue;
            var sinDescuento = CalculadoraVenta.ValorSinDescuento(precio.Value, linea.Cantidad);
            total += sinDescuento - CalculadoraVenta.CalcularDescuento(sinDescuento, linea.Descuento);
        }

        return new VentaEnEsperaDto(
            e.Id,
            e.NumeroCaja,
            cajero,
            e.Nota,
            e.CreadaEl,
            total,
            lineas.Select(l => new LineaEnEsperaDto(
                    l.ProductoId,
                    l.Comun?.Nombre ?? productos.GetValueOrDefault(l.ProductoId)?.Nombre ?? $"Producto {l.ProductoId} (ya no existe)",
                    l.Cantidad,
                    l.Descuento,
                    l.Comun))
                .ToList(),
            e.ClienteId);
    }
}
