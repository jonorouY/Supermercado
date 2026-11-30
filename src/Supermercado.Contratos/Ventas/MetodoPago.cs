using System.Text.Json.Serialization;

namespace Supermercado.Contratos.Ventas;

/// <summary>
/// Cómo pagó el cliente. Por ahora solo efectivo; tarjeta, transferencia, etc. se agregan aquí.
/// IMPORTANTE: no cambie el nombre de uno que ya exista, porque se guarda como texto en la base de datos.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<MetodoPago>))]
public enum MetodoPago
{
    Efectivo,
}
