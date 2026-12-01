using System.Text.Json.Serialization;

namespace Supermercado.Contratos.Productos;

/// <summary>
/// Una fila del Excel. Lo que viene vacío (null) no se cambia en un producto que ya existe.
/// El inventario solo se usa al crear: en un producto que ya existe no se toca (para no pisar las ventas).
/// </summary>
public sealed record FilaImportacionDto(
    int NumeroFila,
    string? CodigoBarras,
    string? Nombre,
    decimal? PrecioVenta,
    decimal? Costo,
    decimal? PorcentajeIva,
    decimal? Stock,
    decimal? StockMinimo,
    string? ErrorLectura = null);

/// <param name="SoloRevisar">true: solo dice qué pasaría (vista previa), sin guardar nada.</param>
public sealed record ImportarProductosDto(IReadOnlyList<FilaImportacionDto> Filas, bool SoloRevisar)
{
    public const int MaximoFilas = 20_000;
}

[JsonConverter(typeof(JsonStringEnumConverter<AccionImportacion>))]
public enum AccionImportacion
{
    Crear,
    Actualizar,
    SinCambios,
    Error,
}

/// <param name="Detalle">Qué cambia ("Precio: $2.800 → $3.000") o por qué no se puede importar.</param>
public sealed record FilaResultadoDto(int NumeroFila, string CodigoBarras, string Nombre, AccionImportacion Accion, string Detalle);

public sealed record ResultadoImportacionDto(bool Guardado, int Crear, int Actualizar, int SinCambios, int Errores,
    IReadOnlyList<FilaResultadoDto> Filas);
