using Supermercado.Contratos.Ventas;

namespace Supermercado.Contratos.Turnos;

/// <summary>Abrir un turno: con cuánto dinero (base) empieza la caja.</summary>
public sealed record AbrirTurnoDto(int NumeroCaja, decimal BaseInicial, string? TokenAutorizacion = null)
{
    public const decimal MaximoDinero = 100_000_000m;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();
        if (NumeroCaja <= 0)
            errores[nameof(NumeroCaja)] = ["El número de caja debe ser mayor que cero."];
        if (BaseInicial < 0)
            errores[nameof(BaseInicial)] = ["La base no puede ser negativa."];
        else if (BaseInicial > MaximoDinero)
            errores[nameof(BaseInicial)] = [$"La base no puede pasar de {MaximoDinero:N0}."];
        return errores;
    }
}

/// <summary>Cerrar un turno: cuánto efectivo se contó en la caja.</summary>
public sealed record CerrarTurnoDto(decimal EfectivoContado, string? Observaciones = null)
{
    public const int MaximoObservaciones = 500;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();
        if (EfectivoContado < 0)
            errores[nameof(EfectivoContado)] = ["El efectivo contado no puede ser negativo."];
        else if (EfectivoContado > AbrirTurnoDto.MaximoDinero)
            errores[nameof(EfectivoContado)] = [$"El efectivo contado no puede pasar de {AbrirTurnoDto.MaximoDinero:N0}."];
        if (Observaciones?.Trim().Length > MaximoObservaciones)
            errores[nameof(Observaciones)] = [$"Las observaciones no pueden tener más de {MaximoObservaciones} caracteres."];
        return errores;
    }
}

/// <summary>
/// La observación del cierre, que se escribe en el paso 2, ya viendo si la caja cuadró.
/// Es opcional (por ejemplo, qué pudo pasar si sobra o falta dinero).
/// </summary>
public sealed record ObservacionCierreDto(string? Observaciones)
{
    /// <summary>Un cajero solo puede cambiarla poco después de cerrar; un administrador, cuando quiera.</summary>
    public static readonly TimeSpan PlazoCajero = TimeSpan.FromHours(1);

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();
        if (Observaciones?.Trim().Length > CerrarTurnoDto.MaximoObservaciones)
            errores[nameof(Observaciones)] = [$"La observación no puede tener más de {CerrarTurnoDto.MaximoObservaciones} caracteres."];
        return errores;
    }
}

/// <summary>
/// Un turno de caja: desde que un cajero abre con una base hasta que cuenta el dinero y cierra.
/// Mientras está abierto, los totales y el cuadre vienen vacíos (el cajero cuenta "a ciegas",
/// sin ver cuánto debería haber, para que el conteo sea honesto).
/// </summary>
/// <param name="EfectivoEsperado">Base + ventas en efectivo. Lo que debería haber en la caja (sin tarjeta ni transferencias).</param>
/// <param name="Diferencia">Contado − esperado. Positivo: sobra dinero. Negativo: falta.</param>
public sealed record TurnoDto(
    long Id,
    int NumeroCaja,
    int UsuarioId,
    string Cajero,
    DateTimeOffset AbiertoEl,
    decimal BaseInicial,
    DateTimeOffset? CerradoEl,
    string? CerradoPor,
    int CantidadVentas,
    decimal TotalVentas,
    decimal TotalIva,
    IReadOnlyList<TotalPorMetodoPagoDto> PorMetodoPago,
    decimal? EfectivoEsperado,
    decimal? EfectivoContado,
    decimal? Diferencia,
    string? Observaciones,
    int CantidadAnuladas = 0,
    decimal TotalAnulado = 0,
    decimal TotalIngresos = 0,
    decimal TotalRetiros = 0,
    decimal TotalGastos = 0,
    decimal TotalAbonos = 0,
    decimal AbonosEfectivo = 0)
{
    public bool Abierto => CerradoEl is null;

    /// <summary>
    /// Lo que entró por tarjeta, Nequi y transferencias (no el fiado, que no entra). No está en la caja: se revisa
    /// contra el datáfono y las apps, no se cuenta con el efectivo.
    /// </summary>
    public decimal OtrosMedios => PorMetodoPago.Where(m => m.MetodoPago is not (MetodoPago.Efectivo or MetodoPago.Credito)).Sum(m => m.Total);

    /// <summary>Lo que se fió en el turno: no entró dinero, el cliente quedó debiendo.</summary>
    public decimal TotalFiado => PorMetodoPago.Where(m => m.MetodoPago == MetodoPago.Credito).Sum(m => m.Total);
}

/// <summary>
/// Cuántas ventas y cuánto dinero entró por un medio de pago (efectivo, tarjeta...).
/// Una venta con pago mixto cuenta en cada medio que usó, solo con la parte pagada con él.
/// </summary>
public sealed record TotalPorMetodoPagoDto(MetodoPago MetodoPago, int CantidadVentas, decimal Total);

/// <summary>
/// Lo que la caja necesita saber al ingresar: si en esta caja ya hay un turno abierto
/// (de este u otro cajero) y si el usuario tiene un turno abierto en otra caja.
/// </summary>
public sealed record TurnoActualDto(TurnoDto? TurnoDeEstaCaja, TurnoDto? TurnoDelUsuario, UltimoCierreDto? UltimoCierreDeEstaCaja = null);

/// <summary>El último turno que se cerró en una caja. Su efectivo contado se puede usar como nueva base.</summary>
/// <param name="Diferencia">Contado − esperado: positivo si sobró dinero, negativo si faltó.</param>
public sealed record UltimoCierreDto(string Cajero, DateTimeOffset CerradoEl, decimal BaseInicial, decimal? Diferencia,
    decimal? EfectivoContado = null);
