using Microsoft.EntityFrameworkCore;
using Supermercado.Api.Datos;
using Supermercado.Api.Dominio;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Endpoints;

/// <summary>
/// Reportes para el dueño: ventas, ganancia, productos, medios de pago, cajeros, IVA y cierres de caja.
/// Solo administradores. (Más adelante se podrá exigir el módulo Reportes de la licencia.)
/// </summary>
public static class ReportesEndpoints
{
    private const int MaximoProductos = 500;
    private const int MaximoEjemplosSinVentas = 30;

    public static void MapReportes(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Reportes)
            .WithTags("Reportes")
            .RequireAuthorization(Politicas.Con(Permiso.Reportes));

        grupo.MapGet("/ventas", Ventas);
        grupo.MapGet("/cierres", Cierres);
    }

    private static async Task<IResult> Ventas(DateOnly desde, DateOnly hasta, PosDbContext db, TimeProvider reloj,
        CancellationToken ct)
    {
        if (RangoReporte.Revisar(desde, hasta) is { } error)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Rango"] = [error] });

        // Los días se cuentan con la hora del PC servidor (Colombia), no la hora UTC.
        var zona = reloj.LocalTimeZone;
        var inicio = VentasEndpoints.InicioDelDiaUtc(desde, zona);
        var fin = VentasEndpoints.InicioDelDiaUtc(hasta.AddDays(1), zona);

        var enRango = db.Ventas.AsNoTracking().Where(v => v.FechaHora >= inicio && v.FechaHora < fin);
        var vigentes = enRango.Where(v => v.AnuladaEl == null);

        // Una fila por venta (pocos datos), para agrupar por día y cajero con la hora local.
        var ventas = await vigentes
            .Select(v => new
            {
                v.FechaHora,
                v.Total,
                v.Subtotal,
                v.TotalIva,
                v.UsuarioId,
                v.NumeroCaja,
                Descuento = v.Detalles.Sum(d => d.Descuento),
                Costo = v.Detalles.Sum(d => d.Cantidad * (d.CostoUnitario ?? (decimal?)d.Producto!.Costo ?? 0m)),
                BaseSinCosto = v.Detalles.Where(d => d.ProductoId == null).Sum(d => d.Base),
            })
            .ToListAsync(ct);

        var anuladas = await enRango.Where(v => v.AnuladaEl != null)
            .GroupBy(v => 1)
            .Select(g => new { Cantidad = g.Count(), Total = g.Sum(v => v.Total) })
            .FirstOrDefaultAsync(ct);

        var porDia = ventas
            .GroupBy(v => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(v.FechaHora, zona).DateTime))
            .OrderBy(g => g.Key)
            .Select(g => new VentasPorDiaDto(g.Key, g.Count(), g.Sum(v => v.Total), Redondear(g.Sum(v => v.Subtotal - v.BaseSinCosto - v.Costo))))
            .ToList();

        var porHora = ventas
            .GroupBy(v => TimeZoneInfo.ConvertTime(v.FechaHora, zona).Hour)
            .OrderBy(g => g.Key)
            .Select(g => new VentasPorHoraDto(g.Key, g.Count(), g.Sum(v => v.Total)))
            .ToList();

        // Por cajero: lo vendido, las anuladas y cuánto recibió por cada medio de pago.
        var anuladasPorUsuario = await enRango.Where(v => v.AnuladaEl != null)
            .GroupBy(v => v.UsuarioId)
            .Select(g => new { UsuarioId = g.Key, Cantidad = g.Count() })
            .ToDictionaryAsync(a => a.UsuarioId ?? 0, a => a.Cantidad, ct);
        var pagosPorUsuario = (await vigentes
                .SelectMany(v => v.Pagos.Select(p => new { v.UsuarioId, p.MetodoPago, p.VentaId, p.Valor }))
                .ToListAsync(ct))
            .GroupBy(p => p.UsuarioId ?? 0)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<VentasPorMetodoDto>)g
                .GroupBy(p => p.MetodoPago)
                .Select(m => new VentasPorMetodoDto(m.Key, m.Select(p => p.VentaId).Distinct().Count(), m.Sum(p => p.Valor)))
                .OrderByDescending(m => m.Total)
                .ToList());

        var nombres = await db.Usuarios.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        var porCajero = ventas
            .GroupBy(v => v.UsuarioId ?? 0)
            .Select(g => new VentasPorCajeroDto(
                nombres.TryGetValue(g.Key, out var nombre) ? nombre : "(sin cajero)",
                g.Count(), g.Sum(v => v.Total),
                anuladasPorUsuario.GetValueOrDefault(g.Key),
                pagosPorUsuario.GetValueOrDefault(g.Key) ?? [],
                g.GroupBy(v => v.NumeroCaja).OrderByDescending(c => c.Count()).First().Key))
            .OrderByDescending(c => c.Total)
            .ToList();

        var porMetodo = (await vigentes
                .SelectMany(v => v.Pagos)
                .GroupBy(p => p.MetodoPago)
                .Select(g => new { Metodo = g.Key, Cantidad = g.Select(p => p.VentaId).Distinct().Count(), Total = g.Sum(p => p.Valor) })
                .ToListAsync(ct))
            .Select(m => new VentasPorMetodoDto(m.Metodo, m.Cantidad, m.Total))
            .OrderByDescending(m => m.Total)
            .ToList();

        // Con un join explícito (y no d.Producto.Costo) PostgreSQL suma el costo en una sola pasada; con la navegación,
        // EF lo convierte en una subconsulta que se repite por cada grupo y el reporte se vuelve lento con muchas ventas.
        var detalles =
            from v in vigentes
            from d in v.Detalles
            join p in db.Productos on d.ProductoId equals (int?)p.Id into catalogo
            from p in catalogo.DefaultIfEmpty()
            select new
            {
                d.ProductoId,
                CategoriaId = p == null ? null : p.CategoriaId,
                d.PorcentajeIva,
                d.Cantidad,
                d.Base,
                d.Iva,
                d.Total,
                Costo = d.Cantidad * (d.CostoUnitario ?? (decimal?)p.Costo ?? 0m),
                BaseConCosto = d.ProductoId == null ? 0m : d.Base,
            };

        var porIva = (await detalles
                .GroupBy(d => d.PorcentajeIva)
                .Select(g => new { Porcentaje = g.Key, Base = g.Sum(d => d.Base), Iva = g.Sum(d => d.Iva), Total = g.Sum(d => d.Total) })
                .ToListAsync(ct))
            .OrderByDescending(i => i.Porcentaje)
            .Select(i => new ResumenIvaDto(i.Porcentaje, i.Base, i.Iva, i.Total))
            .ToList();

        // Una sola pasada por las líneas: lo vendido de cada producto (a lo sumo uno por producto del catálogo).
        // De ahí salen los más vendidos y las categorías, sin volver a recorrer las ventas.
        var porProducto = await detalles
            .GroupBy(d => new { d.ProductoId, d.CategoriaId })
            .Select(g => new
            {
                g.Key.ProductoId,
                g.Key.CategoriaId,
                Cantidad = g.Sum(d => d.Cantidad),
                Total = g.Sum(d => d.Total),
                Base = g.Sum(d => d.Base),
                BaseConCosto = g.Sum(d => d.BaseConCosto),
                Costo = g.Sum(d => d.Costo),
            })
            .ToListAsync(ct);

        var productos = porProducto.OrderByDescending(p => p.Total).Take(MaximoProductos).ToList();
        var ids = productos.Where(p => p.ProductoId.HasValue).Select(p => p.ProductoId!.Value).ToList();
        var datosProductos = await db.Productos.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => new { p.CodigoBarras, p.Nombre }, ct);

        // Ventas por categoría (con la categoría que el producto tiene hoy).
        var categorias = porProducto
            .GroupBy(p => p.CategoriaId)
            .Select(g => new
            {
                CategoriaId = g.Key,
                Productos = g.Count(),
                Cantidad = g.Sum(p => p.Cantidad),
                Total = g.Sum(p => p.Total),
                Base = g.Sum(p => p.Base),
                BaseConCosto = g.Sum(p => p.BaseConCosto),
                Costo = g.Sum(p => p.Costo),
            })
            .ToList();
        var idsCategorias = categorias.Where(c => c.CategoriaId != null).Select(c => c.CategoriaId!.Value).ToList();
        var nombresCategorias = await db.Categorias.AsNoTracking()
            .Where(c => idsCategorias.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Nombre, ct);
        var porCategoria = categorias
            .Select(c => new VentasPorCategoriaDto(
                c.CategoriaId,
                c.CategoriaId is { } id ? nombresCategorias.GetValueOrDefault(id, $"Categoría {id}") : VentasPorCategoriaDto.SinCategoria,
                c.Productos,
                c.Cantidad,
                c.Total,
                Redondear(c.BaseConCosto - c.Costo),
                c.Base))
            .OrderByDescending(c => c.Total)
            .ToList();

        // Productos activos que no se vendieron ni una vez en el periodo (algunos nombres, para mostrar).
        var vendidos = porProducto.Where(p => p.ProductoId.HasValue).Select(p => p.ProductoId!.Value).ToArray();
        var sinVentas = db.Productos.AsNoTracking().Where(p => p.Activo && !vendidos.Contains(p.Id));
        var cantidadSinVentas = await sinVentas.CountAsync(ct);
        var ejemplosSinVentas = await sinVentas.OrderBy(p => p.Nombre).Select(p => p.Nombre).Take(MaximoEjemplosSinVentas).ToListAsync(ct);

        var totalVentas = ventas.Sum(v => v.Total);
        var costoTotal = Redondear(ventas.Sum(v => v.Costo));

        return Results.Ok(new ReporteVentasDto(
            desde,
            hasta,
            ventas.Count,
            totalVentas,
            ventas.Sum(v => v.Subtotal),
            ventas.Sum(v => v.TotalIva),
            costoTotal,
            ventas.Sum(v => v.Subtotal - v.BaseSinCosto) - costoTotal,
            anuladas?.Cantidad ?? 0,
            anuladas?.Total ?? 0,
            porDia,
            porMetodo,
            porCajero,
            porIva,
            productos.Select(p => new ProductoVendidoDto(
                    p.ProductoId ?? 0,
                    p.ProductoId is { } id ? datosProductos.GetValueOrDefault(id)?.CodigoBarras ?? "" : "",
                    p.ProductoId is { } productoId
                        ? datosProductos.GetValueOrDefault(productoId)?.Nombre ?? $"Producto {productoId}"
                        : ProductoComunDto.NombrePorDefecto,
                    p.Cantidad,
                    p.Total,
                    Redondear(p.BaseConCosto - p.Costo),
                    p.Base))
                .ToList(),
            ventas.Sum(v => v.Descuento),
            ventas.Count(v => v.Descuento > 0),
            porHora,
            cantidadSinVentas,
            ejemplosSinVentas,
            porCategoria,
            await db.DatosNegocio.AsNoTracking().Where(d => d.Id == DatosNegocio.IdUnico).Select(d => (bool?)d.CobraIva).FirstOrDefaultAsync(ct) ?? true));
    }

    /// <summary>Cierres de caja hechos entre dos fechas, del más reciente al más antiguo.</summary>
    private static async Task<IResult> Cierres(DateOnly desde, DateOnly hasta, PosDbContext db, TimeProvider reloj,
        CancellationToken ct)
    {
        if (RangoReporte.Revisar(desde, hasta) is { } error)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Rango"] = [error] });

        var zona = reloj.LocalTimeZone;
        var inicio = VentasEndpoints.InicioDelDiaUtc(desde, zona);
        var fin = VentasEndpoints.InicioDelDiaUtc(hasta.AddDays(1), zona);

        var cierres = await db.Turnos.AsNoTracking()
            .Where(t => t.CerradoEl >= inicio && t.CerradoEl < fin)
            .OrderByDescending(t => t.CerradoEl)
            .Select(t => new CierreResumenDto(
                t.Id,
                t.NumeroCaja,
                t.Usuario!.Nombre,
                t.AbiertoEl,
                t.CerradoEl!.Value,
                t.CerradoPor != null ? t.CerradoPor.Nombre : null,
                t.CantidadVentas,
                t.TotalVentas,
                t.BaseInicial,
                t.EfectivoEsperado ?? 0,
                t.EfectivoContado ?? 0,
                t.Diferencia ?? 0,
                t.Observaciones))
            .ToListAsync(ct);

        return Results.Ok(cierres);
    }

    private static decimal Redondear(decimal valor) => Math.Round(valor, 2, MidpointRounding.AwayFromZero);
}
