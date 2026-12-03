using System.Globalization;
using System.Text;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Contratos.Tiquetes;

public enum Alineacion { Izquierda, Centro, Derecha }

/// <summary>
/// Una línea del tiquete. <see cref="Grande"/> imprime al doble de alto y ancho, así que en esa línea
/// solo cabe la mitad de letras.
/// </summary>
public sealed record LineaTiquete(string Texto, Alineacion Alineacion = Alineacion.Izquierda, bool Negrita = false,
    bool Grande = false);

/// <summary>
/// Arma el texto de los tiquetes (venta, cierre de caja, prueba) para un ancho de papel dado en letras:
/// 32 en papel de 58 mm y 48 en papel de 80 mm. No sabe nada de impresoras: solo decide qué va en
/// cada línea, así se puede probar sin imprimir.
/// </summary>
public static class DisenoTiquete
{
    public const int ColumnasPapel58 = 32;
    public const int ColumnasPapel80 = 48;
    public const int MinimoColumnas = 24;
    public const int MaximoColumnas = 64;

    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    // ───────────────────────────── Tiquetes ─────────────────────────────

    public static IReadOnlyList<LineaTiquete> Venta(DatosNegocioDto negocio, VentaDto venta, string? cajero, int columnas)
    {
        columnas = Ajustar(columnas);
        var t = new List<LineaTiquete>();
        Encabezado(t, negocio, columnas);

        t.Add(Separador(columnas));
        if (venta.Anulada)
            MarcaAnulada(t, venta, columnas);
        t.Add(new(DosColumnas($"Venta #{venta.Id}", $"Caja {venta.NumeroCaja}", columnas)));
        t.Add(new(Fecha(venta.FechaHora)));
        if (!string.IsNullOrWhiteSpace(cajero))
            t.AddRange(Envolver("Cajero: " + cajero.Trim(), columnas).Select(l => new LineaTiquete(l)));
        if (venta.Cliente is { } cliente)
        {
            t.AddRange(Envolver("Cliente: " + cliente.Nombre, columnas).Select(l => new LineaTiquete(l)));
            t.Add(new(Cortar(cliente.Documento, columnas)));
        }
        t.Add(Separador(columnas));

        foreach (var linea in venta.Lineas)
            Producto(t, linea, columnas);

        t.Add(Separador(columnas));
        var unidades = venta.Lineas.Sum(l => l.Cantidad);
        t.Add(new(Cortar($"Productos: {venta.Lineas.Count}   Unidades: {Cantidad(unidades)}", columnas)));
        // Si el negocio no cobra IVA (Ajustes) y la venta no lo tiene, el tiquete no habla de IVA.
        var conIva = negocio.CobraIva || venta.TotalIva != 0;
        if (conIva)
        {
            t.Add(new(DosColumnas("Subtotal sin IVA", Dinero(venta.Subtotal), columnas)));
            foreach (var iva in venta.DesgloseIva.Where(i => i.Iva != 0).OrderByDescending(i => i.Porcentaje))
                t.Add(new(DosColumnas($"IVA {Porcentaje(iva.Porcentaje)}", Dinero(iva.Iva), columnas)));
        }
        t.Add(new(DosColumnas("TOTAL", Dinero(venta.Total), columnas / 2), Negrita: true, Grande: true));
        if (venta.TotalDescuento > 0)
            t.Add(new(DosColumnas("Usted ahorró", Dinero(venta.TotalDescuento), columnas), Negrita: true));

        t.Add(Separador(columnas));
        foreach (var pago in venta.Pagos)
        {
            t.Add(new(DosColumnas(pago.MetodoPago.Nombre(), Dinero(pago.Valor), columnas)));
            if (!string.IsNullOrWhiteSpace(pago.Referencia))
                t.Add(new(Cortar("  Aprob.: " + pago.Referencia.Trim(), columnas)));
        }
        if (venta.Cambio > 0)
            t.Add(new(DosColumnas("Cambio", Dinero(venta.Cambio), columnas), Negrita: true));

        // Fiado: el cliente firma lo que queda debiendo.
        if (venta.Pagos.Where(p => p.MetodoPago == MetodoPago.Credito).Sum(p => p.Valor) is > 0 and var fiado)
        {
            t.Add(Separador(columnas));
            t.Add(new(DosColumnas("A CREDITO", Dinero(fiado), columnas), Negrita: true));
            t.Add(new(""));
            t.Add(new(""));
            t.Add(new(new string('_', Math.Min(columnas, 32))));
            t.Add(new("Firma del cliente"));
        }

        // Discriminación del IVA por tarifa (base gravable e impuesto).
        if (conIva && venta.DesgloseIva.Count > 0)
        {
            t.Add(Separador(columnas));
            t.Add(new(TresColumnas("Tarifa", "Base", "IVA", columnas)));
            foreach (var iva in venta.DesgloseIva.OrderByDescending(i => i.Porcentaje))
                t.Add(new(TresColumnas(Porcentaje(iva.Porcentaje), Dinero(iva.Base), Dinero(iva.Iva), columnas)));
        }

        if (venta.Anulada)
        {
            t.Add(Separador(columnas));
            MarcaAnulada(t, venta, columnas);
        }

        Pie(t, negocio, columnas);
        return t;
    }

    /// <summary>Aviso grande de que la venta no es válida, con la fecha y el motivo.</summary>
    private static void MarcaAnulada(List<LineaTiquete> t, VentaDto venta, int columnas)
    {
        t.AddRange(Envolver("*** ANULADA ***", columnas / 2).Select(l => new LineaTiquete(l, Alineacion.Centro, true, true)));
        if (venta.AnuladaEl is { } anulada)
            t.Add(new("Anulada: " + Fecha(anulada), Alineacion.Centro));
        if (!string.IsNullOrWhiteSpace(venta.MotivoAnulacion))
            t.AddRange(Envolver("Motivo: " + venta.MotivoAnulacion, columnas).Select(l => new LineaTiquete(l, Alineacion.Centro)));
    }

    public static IReadOnlyList<LineaTiquete> Cierre(DatosNegocioDto negocio, TurnoDto turno, int columnas)
    {
        columnas = Ajustar(columnas);
        var t = new List<LineaTiquete>();
        if (!string.IsNullOrWhiteSpace(negocio.Nombre))
            t.AddRange(Envolver(negocio.Nombre, columnas).Select(l => new LineaTiquete(l, Alineacion.Centro, Negrita: true)));
        t.AddRange(Envolver("CIERRE DE CAJA", columnas / 2).Select(l => new LineaTiquete(l, Alineacion.Centro, true, true)));

        t.Add(Separador(columnas));
        t.Add(new(DosColumnas($"Turno #{turno.Id}", $"Caja {turno.NumeroCaja}", columnas)));
        t.AddRange(Envolver("Cajero: " + turno.Cajero, columnas).Select(l => new LineaTiquete(l)));
        t.Add(new("Abrió:  " + Fecha(turno.AbiertoEl)));
        if (turno.CerradoEl is { } cerrado)
            t.Add(new("Cerró:  " + Fecha(cerrado)));
        if (!string.IsNullOrWhiteSpace(turno.CerradoPor) && turno.CerradoPor != turno.Cajero)
            t.AddRange(Envolver("Cerrado por: " + turno.CerradoPor, columnas).Select(l => new LineaTiquete(l)));

        t.Add(Separador(columnas));
        t.Add(new(DosColumnas("Ventas", turno.CantidadVentas.ToString(Colombia), columnas)));
        t.Add(new(DosColumnas("Total vendido", Dinero(turno.TotalVentas), columnas), Negrita: true));
        if (negocio.CobraIva || turno.TotalIva != 0)
            t.Add(new(DosColumnas("IVA incluido", Dinero(turno.TotalIva), columnas)));
        if (turno.CantidadAnuladas > 0)
            t.Add(new(DosColumnas($"Anuladas ({turno.CantidadAnuladas}, no suman)", Dinero(turno.TotalAnulado), columnas)));

        if (turno.PorMetodoPago.Count > 0)
        {
            t.Add(Separador(columnas));
            t.Add(new("Por medio de pago:"));
            foreach (var medio in turno.PorMetodoPago)
                t.Add(new(DosColumnas($"  {medio.MetodoPago.Nombre()} ({medio.CantidadVentas})", Dinero(medio.Total), columnas)));
        }

        t.Add(Separador(columnas));
        t.Add(new(DosColumnas("Base inicial", Dinero(turno.BaseInicial), columnas)));
        var efectivo = turno.PorMetodoPago.Where(m => m.MetodoPago == MetodoPago.Efectivo).Sum(m => m.Total);
        t.Add(new(DosColumnas("Ventas en efectivo", Dinero(efectivo), columnas)));
        if (turno.AbonosEfectivo > 0)
            t.Add(new(DosColumnas("+ Abonos en efectivo", Dinero(turno.AbonosEfectivo), columnas)));
        if (turno.TotalIngresos > 0)
            t.Add(new(DosColumnas("+ Ingresos a la caja", Dinero(turno.TotalIngresos), columnas)));
        if (turno.TotalRetiros > 0)
            t.Add(new(DosColumnas("- Retiros", Dinero(turno.TotalRetiros), columnas)));
        if (turno.TotalGastos > 0)
            t.Add(new(DosColumnas("- Gastos", Dinero(turno.TotalGastos), columnas)));
        if (turno.EfectivoEsperado is { } esperado)
            t.Add(new(DosColumnas("Efectivo esperado", Dinero(esperado), columnas)));
        if (turno.EfectivoContado is { } contado)
            t.Add(new(DosColumnas("Efectivo contado", Dinero(contado), columnas)));
        if (turno.Diferencia is { } diferencia)
        {
            var resultado = diferencia switch
            {
                0 => "CUADRA",
                > 0 => "SOBRA " + Dinero(diferencia),
                _ => "FALTA " + Dinero(-diferencia),
            };
            t.Add(new(DosColumnas("Resultado", resultado, columnas), Negrita: true));
        }
        if (turno.OtrosMedios > 0)
            t.Add(new(DosColumnas("Otros medios", Dinero(turno.OtrosMedios), columnas)));

        if (!string.IsNullOrWhiteSpace(turno.Observaciones))
        {
            t.Add(Separador(columnas));
            t.Add(new("Observaciones:"));
            foreach (var parrafo in turno.Observaciones.Replace("\r\n", "\n").Split('\n'))
                t.AddRange(Envolver(parrafo, columnas).Select(l => new LineaTiquete(l)));
        }

        t.Add(new(""));
        t.Add(new(""));
        t.Add(new(new string('_', Math.Min(columnas, 30)), Alineacion.Centro));
        t.Add(new("Firma del cajero", Alineacion.Centro));
        t.Add(new(""));
        t.Add(new("Impreso: " + Fecha(DateTimeOffset.Now)));
        return t;
    }

    /// <summary>Comprobante de un retiro, gasto o ingreso de caja, con espacio para firmar.</summary>
    public static IReadOnlyList<LineaTiquete> MovimientoCaja(DatosNegocioDto negocio, MovimientoCajaDto movimiento,
        int numeroCaja, string cajero, int columnas)
    {
        columnas = Ajustar(columnas);
        var t = new List<LineaTiquete>();
        if (!string.IsNullOrWhiteSpace(negocio.Nombre))
            t.AddRange(Envolver(negocio.Nombre, columnas).Select(l => new LineaTiquete(l, Alineacion.Centro, Negrita: true)));
        t.AddRange(Envolver(movimiento.Tipo.Nombre().ToUpperInvariant() + " DE CAJA", columnas / 2)
            .Select(l => new LineaTiquete(l, Alineacion.Centro, true, true)));

        t.Add(Separador(columnas));
        t.Add(new(DosColumnas($"Comprobante #{movimiento.Id}", $"Caja {numeroCaja}", columnas)));
        t.Add(new($"Turno #{movimiento.TurnoId}"));
        t.Add(new(Fecha(movimiento.FechaHora)));
        t.AddRange(Envolver("Cajero: " + cajero, columnas).Select(l => new LineaTiquete(l)));
        t.AddRange(Envolver("Autorizó: " + movimiento.RegistradoPor, columnas).Select(l => new LineaTiquete(l)));
        t.Add(Separador(columnas));
        t.AddRange(Envolver("Concepto: " + movimiento.Concepto, columnas).Select(l => new LineaTiquete(l)));
        t.Add(new(DosColumnas("VALOR", Dinero(movimiento.Valor), columnas / 2), Negrita: true, Grande: true));

        foreach (var firma in new[] { "Firma de quien entrega", "Firma de quien recibe" })
        {
            t.Add(new(""));
            t.Add(new(""));
            t.Add(new(new string('_', Math.Min(columnas, 30)), Alineacion.Centro));
            t.Add(new(firma, Alineacion.Centro));
        }
        return t;
    }

    public static IReadOnlyList<LineaTiquete> Prueba(DatosNegocioDto negocio, string impresora, int columnas)
    {
        columnas = Ajustar(columnas);
        var t = new List<LineaTiquete>();
        Encabezado(t, negocio, columnas);
        t.Add(Separador(columnas));
        t.AddRange(Envolver("PRUEBA", columnas / 2).Select(l => new LineaTiquete(l, Alineacion.Centro, true, true)));
        t.AddRange(Envolver("Impresora: " + impresora, columnas).Select(l => new LineaTiquete(l)));
        t.Add(new($"Ancho: {columnas} letras por linea"));
        t.Add(new(Regla(columnas)));
        foreach (var texto in new[]
                 {
                     "Si la fila de numeros de arriba ocupa todo el ancho sin partirse, el ancho esta bien.",
                     "Tildes: áéíóú ÁÉÍÓÚ ñÑ ¿? ¡!",
                     "Si las tildes salen mal, marque \"Quitar tildes\" en la configuracion.",
                 })
            t.AddRange(Envolver(texto, columnas).Select(l => new LineaTiquete(l)));
        t.Add(new(DosColumnas("Negrita", Dinero(12_500), columnas), Negrita: true));
        t.Add(new(DosColumnas("TOTAL", Dinero(12_500), columnas / 2), Negrita: true, Grande: true));
        t.Add(new(Fecha(DateTimeOffset.Now)));
        Pie(t, negocio, columnas);
        return t;
    }

    // ───────────────────────────── Partes ─────────────────────────────

    private static void Encabezado(List<LineaTiquete> t, DatosNegocioDto negocio, int columnas)
    {
        if (!string.IsNullOrWhiteSpace(negocio.Nombre))
            t.AddRange(Envolver(negocio.Nombre, columnas / 2).Select(l => new LineaTiquete(l, Alineacion.Centro, true, true)));
        Centrado(t, negocio.RazonSocial, columnas);
        Centrado(t, string.IsNullOrWhiteSpace(negocio.Nit) ? null : "NIT " + negocio.Nit.Trim(), columnas);
        Centrado(t, negocio.Direccion, columnas);
        var ciudadTelefono = string.Join(" - ",
            new[] { negocio.Ciudad, string.IsNullOrWhiteSpace(negocio.Telefono) ? null : "Tel. " + negocio.Telefono.Trim() }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
        Centrado(t, ciudadTelefono, columnas);
        Centrado(t, negocio.Encabezado, columnas);
    }

    private static void Pie(List<LineaTiquete> t, DatosNegocioDto negocio, int columnas)
    {
        if (string.IsNullOrWhiteSpace(negocio.MensajePie))
            return;
        t.Add(Separador(columnas));
        Centrado(t, negocio.MensajePie, columnas);
    }

    /// <summary>
    /// Un producto: nombre, cantidad y lo que vale SIN descuento; si tuvo descuento, debajo va una línea
    /// "Descuento 10 %  -$1.000" (así las líneas suman el TOTAL).
    /// </summary>
    private static void Producto(List<LineaTiquete> t, DetalleVentaDto linea, int columnas)
    {
        var total = Dinero(linea.TotalSinDescuento);
        var nombre = Envolver(linea.Nombre, columnas);

        if (linea.Cantidad == 1)
        {
            // Una unidad: el total va en la misma línea del nombre, si cabe.
            var ultima = nombre[^1];
            t.AddRange(nombre.Take(nombre.Count - 1).Select(l => new LineaTiquete(l)));
            if (ultima.Length + 1 + total.Length <= columnas)
            {
                t.Add(new(DosColumnas(ultima, total, columnas)));
            }
            else
            {
                t.Add(new(ultima));
                t.Add(new(total, Alineacion.Derecha));
            }
        }
        else
        {
            t.AddRange(nombre.Select(l => new LineaTiquete(l)));
            var detalle = $"  {Cantidad(linea.Cantidad)} x {Dinero(linea.PrecioUnitario)}";
            t.Add(new(DosColumnas(detalle, total, columnas)));
        }

        if (linea.Descuento > 0)
        {
            var texto = linea.PorcentajeDescuento is { } porcentaje ? $"  Descuento {Porcentaje(porcentaje)}" : "  Descuento";
            t.Add(new(DosColumnas(texto, "-" + Dinero(linea.Descuento), columnas)));
        }
    }

    private static void Centrado(List<LineaTiquete> t, string? texto, int columnas)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return;
        foreach (var parrafo in texto.Replace("\r\n", "\n").Split('\n'))
            t.AddRange(Envolver(parrafo, columnas).Select(l => new LineaTiquete(l, Alineacion.Centro)));
    }

    private static LineaTiquete Separador(int columnas) => new(new string('-', columnas));

    // ───────────────────────────── Texto ─────────────────────────────

    /// <summary>Texto a la izquierda y valor a la derecha, llenando el ancho con espacios.</summary>
    public static string DosColumnas(string izquierda, string derecha, int ancho)
    {
        var espacio = ancho - derecha.Length - 1;
        if (espacio < 1)
            return Cortar(derecha, ancho);
        var izq = Cortar(izquierda, espacio);
        return izq + new string(' ', ancho - izq.Length - derecha.Length) + derecha;
    }

    private static string TresColumnas(string a, string b, string c, int ancho)
    {
        var columnaC = Math.Max(c.Length, (ancho - 2) / 3);
        var columnaB = Math.Max(b.Length, (ancho - 2) / 3);
        var columnaA = Math.Max(1, ancho - columnaB - columnaC - 2);
        return Cortar(Cortar(a, columnaA).PadRight(columnaA) + " " + b.PadLeft(columnaB) + " " + c.PadLeft(columnaC), ancho);
    }

    /// <summary>Parte un texto en líneas del ancho dado, sin cortar palabras (salvo las más largas que el ancho).</summary>
    public static IReadOnlyList<string> Envolver(string? texto, int ancho)
    {
        ancho = Math.Max(1, ancho);
        var lineas = new List<string>();
        var actual = new StringBuilder();

        foreach (var palabra in (texto ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var resto = palabra;
            while (resto.Length > ancho)
            {
                if (actual.Length > 0)
                {
                    lineas.Add(actual.ToString());
                    actual.Clear();
                }
                lineas.Add(resto[..ancho]);
                resto = resto[ancho..];
            }

            if (actual.Length > 0 && actual.Length + 1 + resto.Length > ancho)
            {
                lineas.Add(actual.ToString());
                actual.Clear();
            }
            if (actual.Length > 0)
                actual.Append(' ');
            actual.Append(resto);
        }

        if (actual.Length > 0 || lineas.Count == 0)
            lineas.Add(actual.ToString());
        return lineas;
    }

    /// <summary>Cambia "áéíóúñ" por "aeioun" y quita "¿¡", para impresoras que no imprimen bien las tildes.</summary>
    public static string SinTildes(string texto)
    {
        var sb = new StringBuilder(texto.Length);
        foreach (var c in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '¿' or '¡')
                continue;
            sb.Append(c);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static string Dinero(decimal valor) =>
        (valor < 0 ? "-$" : "$") + Math.Abs(valor).ToString(valor % 1 == 0 ? "#,0" : "#,0.00", Colombia);

    private static string Cantidad(decimal valor) => valor.ToString("0.###", Colombia);

    private static string Porcentaje(decimal valor) => valor.ToString("0.##", Colombia) + "%";

    private static string Fecha(DateTimeOffset fecha) => fecha.ToLocalTime().ToString("dd/MM/yyyy h:mm tt", Colombia);

    private static string Cortar(string texto, int ancho) => texto.Length <= ancho ? texto : texto[..Math.Max(0, ancho)];

    private static string Regla(int columnas) =>
        string.Concat(Enumerable.Range(1, columnas).Select(i => (char)('0' + i % 10)));

    private static int Ajustar(int columnas) => Math.Clamp(columnas, MinimoColumnas, MaximoColumnas);
}
