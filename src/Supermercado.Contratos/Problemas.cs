namespace Supermercado.Contratos;

/// <summary>
/// Títulos de algunos errores del servidor que la caja necesita reconocer para reaccionar distinto
/// (por ejemplo, actualizar los precios si cambiaron).
/// </summary>
public static class Problemas
{
    public const string PreciosCambiaron = "Los precios cambiaron";
    public const string SinTurno = "No hay turno abierto";
    public const string ProductoModificado = "Otra persona modificó el producto";
    public const string DescuentoSinAutorizacion = "El descuento necesita autorización";
    public const string ComunSinAutorizacion = "El producto común necesita autorización";
    public const string CreditoSinAutorizacion = "El crédito pasa del cupo";
    public const string UsuarioConHistorial = "El usuario tiene historial";
    public const string ProductoConVentas = "El producto tiene ventas";
}
