using System.Text.Json.Serialization;

namespace Supermercado.Contratos.Licencias;

/// <summary>
/// Funciones del programa que se pueden activar o desactivar según el plan que pague el cliente.
/// IMPORTANTE: no cambie el nombre de un módulo que ya exista, porque las licencias
/// emitidas guardan estos nombres como texto.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<Modulo>))]
public enum Modulo
{
    /// <summary>Catálogo de productos (siempre incluido).</summary>
    Productos,
    /// <summary>Registrar ventas en la caja.</summary>
    Ventas,
    /// <summary>Apertura y cierre de caja, arqueo.</summary>
    Caja,
    /// <summary>Entradas, salidas y ajustes de inventario.</summary>
    Inventario,
    /// <summary>Clientes y cuentas por cobrar (fiado).</summary>
    Clientes,
    /// <summary>Proveedores y compras.</summary>
    Proveedores,
    /// <summary>Reportes de ventas, utilidades, etc.</summary>
    Reportes,
    /// <summary>Permite conectar más de una caja (PCs secundarias) al servidor.</summary>
    VariasCajas,
    /// <summary>Acceso desde la app de celular para actualizar productos.</summary>
    AppMovil,
    /// <summary>Facturación electrónica DIAN (pendiente, aún no implementado).</summary>
    FacturacionElectronica,
}
