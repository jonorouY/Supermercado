namespace Supermercado.Contratos.Turnos;

/// <summary>Cuentas del cierre de caja (cuadre). Las usan el servidor y las pruebas.</summary>
public static class CalculadoraCierre
{
    /// <summary>
    /// Lo que debería haber en la caja: la base con la que se abrió, más lo que entró en efectivo por
    /// ventas e ingresos, menos lo que salió por retiros y gastos.
    /// </summary>
    public static decimal EfectivoEsperado(decimal baseInicial, decimal ventasEfectivo, decimal ingresos = 0,
        decimal retiros = 0, decimal gastos = 0, decimal abonosEfectivo = 0) =>
        baseInicial + ventasEfectivo + abonosEfectivo + ingresos - retiros - gastos;

    /// <summary>Positivo: sobra dinero. Negativo: falta. Cero: la caja cuadra.</summary>
    public static decimal Diferencia(decimal efectivoContado, decimal efectivoEsperado) => efectivoContado - efectivoEsperado;
}
