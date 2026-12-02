using Supermercado.Contratos.Clientes;

namespace Supermercado.Api.Dominio;

/// <summary>
/// Un cliente (tabla "clientes"): se puede poner en una venta para que salga en el tiquete y, más adelante,
/// en la factura electrónica. El documento (tipo + número) no se repite.
/// </summary>
public class Cliente
{
    public int Id { get; set; }

    public TipoDocumento TipoDocumento { get; set; }

    /// <summary>Sin puntos ni espacios (1020304, 900123456-7).</summary>
    public string NumeroDocumento { get; set; } = "";

    public string Nombre { get; set; } = "";

    public string? Telefono { get; set; }

    public string? Correo { get; set; }

    public string? Direccion { get; set; }

    /// <summary>Hasta cuánto se le fía sin clave de administrador (0: cada fiado la pide).</summary>
    public decimal CupoCredito { get; set; }

    public DateTimeOffset CreadoEl { get; set; }
}

/// <summary>Un proveedor (tabla "proveedores"): sus datos de contacto para hacer pedidos.</summary>
public class Proveedor
{
    public int Id { get; set; }

    public string Nombre { get; set; } = "";

    public string? Nit { get; set; }

    public string? Telefono { get; set; }

    /// <summary>El vendedor o persona de contacto.</summary>
    public string? Contacto { get; set; }

    /// <summary>Cuándo pasa el vendedor o se hace el pedido, por ejemplo "Lunes y jueves".</summary>
    public string? DiasVisita { get; set; }

    public string? Notas { get; set; }
}
