using System.Text.Json.Serialization;

namespace Supermercado.Contratos.Productos;

/// <summary>Por qué cambió el inventario de un producto. Viaja como texto ("Compra", "Ajuste"...).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TipoMovimiento>))]
public enum TipoMovimiento
{
    /// <summary>Inventario con el que se creó el producto.</summary>
    InventarioInicial,

    /// <summary>Llegó mercancía del proveedor (suma).</summary>
    Compra,

    /// <summary>Corrección manual: conteo físico, daño, vencimiento, robo...</summary>
    Ajuste,

    /// <summary>Se vendió en una caja (resta). Lo registra el servidor al guardar la venta.</summary>
    Venta,

    /// <summary>Se anuló una venta y el producto volvió al inventario (suma).</summary>
    Anulacion,
}

/// <summary>
/// Sumar o restar inventario a un producto. La cantidad es relativa (+12 llegaron, -2 se dañaron),
/// así nunca se pisan las ventas que las cajas hacen al mismo tiempo.
/// </summary>
/// <param name="CostoUnitario">Solo al llegar mercancía: el nuevo costo por unidad del producto (null: no se cambia).</param>
public sealed record AjusteStockDto(decimal Cantidad, TipoMovimiento Tipo = TipoMovimiento.Ajuste, string? Nota = null,
    decimal? CostoUnitario = null)
{
    public const int MaximoNota = 200;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();

        if (Cantidad == 0)
            errores[nameof(Cantidad)] = ["La cantidad no puede ser cero."];
        else if (Math.Abs(Cantidad) > GuardarProductoDto.MaximoStock)
            errores[nameof(Cantidad)] = [$"La cantidad no puede pasar de {GuardarProductoDto.MaximoStock:N0}."];
        else if (decimal.Round(Cantidad, 3) != Cantidad)
            errores[nameof(Cantidad)] = ["La cantidad puede tener máximo 3 decimales."];

        if (Tipo is not (TipoMovimiento.Compra or TipoMovimiento.Ajuste))
            errores[nameof(Tipo)] = ["Solo se pueden registrar compras o ajustes."];
        else if (Tipo == TipoMovimiento.Compra && Cantidad < 0)
            errores.TryAdd(nameof(Cantidad), ["Una compra debe sumar inventario (cantidad positiva)."]);

        if (CostoUnitario is { } costo)
        {
            if (Tipo != TipoMovimiento.Compra)
                errores[nameof(CostoUnitario)] = ["El costo solo se cambia cuando llega mercancía."];
            else if (costo <= 0 || costo > GuardarProductoDto.MaximoPrecio)
                errores[nameof(CostoUnitario)] = [$"El costo debe ser mayor que cero y máximo {GuardarProductoDto.MaximoPrecio:N0}."];
        }

        if (Nota is { Length: > MaximoNota })
            errores[nameof(Nota)] = [$"La nota no puede tener más de {MaximoNota} caracteres."];

        return errores;
    }
}

/// <summary>Un cambio de inventario, tal como lo devuelve la API (historial del producto).</summary>
public sealed record MovimientoInventarioDto(
    long Id,
    int ProductoId,
    TipoMovimiento Tipo,
    decimal Cantidad,
    string? Nota,
    long? VentaId,
    int? UsuarioId,
    DateTimeOffset FechaHora,
    string? Usuario = null);
