namespace Supermercado.Contratos.Turnos;

/// <summary>Cuentas del cierre de caja (cuadre). Las usan el servidor y las pruebas.</summary>
public static class CalculadoraCierre
{
    /// <summary>
    /// Lo que debería haber en la caja: la base con la que se abrió más todo lo que entró en efectivo.
    /// Cuando existan retiros o pagos desde la caja, se restan aquí.
    /// </summary>
    public static decimal EfectivoEsperado(decimal baseInicial, decimal ventasEfectivo) => baseInicial + ventasEfectivo;

    /// <summary>Positivo: sobra dinero. Negativo: falta. Cero: la caja cuadra.</summary>
    public static decimal Diferencia(decimal efectivoContado, decimal efectivoEsperado) => efectivoContado - efectivoEsperado;
}
