using System.Text.Json.Serialization;

namespace Supermercado.Contratos.Usuarios;

/// <summary>
/// Qué puede hacer un usuario.
/// IMPORTANTE: no cambie el nombre de uno que ya exista, porque se guarda como texto en la base de datos.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<Rol>))]
public enum Rol
{
    /// <summary>Vende, abre y cierra su propio turno.</summary>
    Cajero,

    /// <summary>Todo lo del cajero, y además administra productos y usuarios, y puede cerrar turnos de otros.</summary>
    Administrador,
}
