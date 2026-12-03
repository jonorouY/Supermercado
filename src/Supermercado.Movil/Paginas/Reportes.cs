using System.Globalization;
using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Movil.Paginas;

/// <summary>Un periodo para los reportes: "Hoy", "Ayer", "7 días"...</summary>
internal sealed record Periodo(string Nombre, Func<DateOnly, (DateOnly Desde, DateOnly Hasta)> Rango)
{
    public static DateOnly Hoy => DateOnly.FromDateTime(DateTime.Now);

    public static readonly Periodo HoyMismo = new("Hoy", hoy => (hoy, hoy));
    public static readonly Periodo Ayer = new("Ayer", hoy => (hoy.AddDays(-1), hoy.AddDays(-1)));
    public static readonly Periodo Semana = new("7 días", hoy => (hoy.AddDays(-6), hoy));
    public static readonly Periodo EsteMes = new("Este mes", hoy => (new DateOnly(hoy.Year, hoy.Month, 1), hoy));
    public static readonly Periodo MesPasado = new("Mes pasado", hoy =>
    {
        var inicio = new DateOnly(hoy.Year, hoy.Month, 1).AddMonths(-1);
        return (inicio, inicio.AddMonths(1).AddDays(-1));
    });
    public static readonly Periodo Treinta = new("30 días", hoy => (hoy.AddDays(-29), hoy));

    /// <summary>"Martes 2 de diciembre" o "1 dic. – 2 dic.".</summary>
    public static string Texto(DateOnly desde, DateOnly hasta)
    {
        var cultura = CultureInfo.CurrentCulture;
        if (desde == hasta)
            return Ui.Mayuscula(desde.ToString("dddd d 'de' MMMM", cultura));
        return $"{desde.ToString("d MMM", cultura)} – {hasta.ToString("d MMM yyyy", cultura)}";
    }
}

/// <summary>
/// Base de las pantallas de reportes: pastillas de periodo arriba, contenido debajo y "deslizar para actualizar".
/// </summary>
public abstract class PaginaReporte : ContentPage
{
    private readonly HorizontalStackLayout _pastillas = new() { Spacing = 8 };
    private readonly Label _rango = Ui.Etiqueta("", 14, color: Ui.TextoSuave);
    private readonly RefreshView _refrescar;
    private readonly IReadOnlyList<Periodo> _periodos;
    private Periodo _periodo;
    private CancellationTokenSource? _carga;

    /// <summary>Donde cada reporte pone lo suyo.</summary>
    protected VerticalStackLayout Contenido { get; } = new() { Spacing = 10 };

    private protected PaginaReporte(string titulo, IReadOnlyList<Periodo> periodos)
    {
        Title = titulo;
        BackgroundColor = Ui.Fondo;
        ToolbarItems.Add(Ui.BotonSalir(this));
        _periodos = periodos;
        _periodo = periodos[0];

        foreach (var periodo in periodos)
        {
            var pastilla = Ui.Pastilla(periodo.Nombre);
            pastilla.Clicked += async (_, _) =>
            {
                _periodo = periodo;
                await CargarAsync();
            };
            _pastillas.Add(pastilla);
        }

        var pagina = new VerticalStackLayout { Spacing = 8, Padding = new Thickness(16, 12, 16, 28) };
        pagina.Add(Ui.Etiqueta($"Hola, {App.Api.Usuario?.Nombre}", 15, color: Ui.TextoSuave));
        pagina.Add(new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = _pastillas,
        });
        pagina.Add(_rango);
        pagina.Add(Contenido);

        _refrescar = new RefreshView { Content = new ScrollView { Content = pagina }, RefreshColor = Ui.AcentoFuerte };
        _refrescar.Refreshing += async (_, _) => await CargarAsync();
        Content = _refrescar;
    }

    private bool _cargadoUnaVez;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        // Al volver a la pestaña se actualiza solo (las ventas de hoy cambian a cada rato).
        await CargarAsync(mostrarCargando: !_cargadoUnaVez);
        _cargadoUnaVez = true;
    }

    private async Task CargarAsync(bool mostrarCargando = true)
    {
        _carga?.Cancel();
        var carga = _carga = new CancellationTokenSource();

        for (var i = 0; i < _periodos.Count; i++)
            Ui.Marcar((Button)_pastillas[i], _periodos[i] == _periodo);
        var (desde, hasta) = _periodo.Rango(Periodo.Hoy);
        _rango.Text = Periodo.Texto(desde, hasta);

        if (mostrarCargando && !_refrescar.IsRefreshing)
        {
            Contenido.Clear();
            Contenido.Add(new ActivityIndicator { IsRunning = true, Color = Ui.AcentoFuerte, Margin = new Thickness(0, 40) });
        }

        try
        {
            var vistas = await ConstruirAsync(desde, hasta, carga.Token);
            if (carga.IsCancellationRequested)
                return;
            Contenido.Clear();
            foreach (var vista in vistas)
                Contenido.Add(vista);
        }
        catch (OperationCanceledException) when (carga.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (carga.IsCancellationRequested || await Ui.SesionVencidaAsync(this, ex))
                return;
            Contenido.Clear();
            Contenido.Add(Ui.Error(ex.Message, () => CargarAsync()));
        }
        finally
        {
            if (!carga.IsCancellationRequested)
                _refrescar.IsRefreshing = false;
        }
    }

    /// <summary>Pide los datos al servidor y arma lo que se muestra.</summary>
    protected abstract Task<IReadOnlyList<View>> ConstruirAsync(DateOnly desde, DateOnly hasta, CancellationToken ct);

    protected static View Seccion(string titulo, IEnumerable<View> filas)
    {
        var lista = new VerticalStackLayout();
        foreach (var fila in filas)
            lista.Add(fila);
        var seccion = new VerticalStackLayout();
        seccion.Add(Ui.Titulo(titulo));
        seccion.Add(Ui.Tarjeta(lista, 14));
        return seccion;
    }

    protected static View Vacio(string mensaje) =>
        Ui.Tarjeta(Ui.Etiqueta(mensaje, 15, color: Ui.TextoSuave), 20).Margen(0, 12, 0, 0);
}

/// <summary>Cuánto se vendió y se ganó, por medio de pago, por cajero, por hora o día y lo más vendido.</summary>
public sealed class PaginaResumen : PaginaReporte
{
    public PaginaResumen()
        : base("Ventas", [Periodo.HoyMismo, Periodo.Ayer, Periodo.Semana, Periodo.EsteMes, Periodo.MesPasado])
    {
    }

    protected override async Task<IReadOnlyList<View>> ConstruirAsync(DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        var r = await App.Api.ReporteVentasAsync(desde, hasta, ct);
        var vistas = new List<View>();

        // Los cuatro números grandes, en dos columnas.
        var cuadros = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) },
            ColumnSpacing = 10,
            RowSpacing = 10,
        };
        cuadros.Add(Ui.Indicador("Vendido", Ui.Pesos(r.TotalVentas), Cantidad(r.CantidadVentas, "venta", "ventas")), 0, 0);
        cuadros.Add(Ui.Indicador(r.CobraIva ? "Ganancia sin IVA" : "Ganancia", Ui.Pesos(r.Ganancia),
            r.CobraIva ? $"{r.MargenPorcentaje:0.#} % de lo vendido sin IVA" : $"{r.MargenPorcentaje:0.#} % de lo vendido",
            r.Ganancia < 0 ? Ui.Rojo : Ui.Verde), 1, 0);
        cuadros.Add(Ui.Indicador("Venta promedio", Ui.Pesos(r.TicketPromedio), "por cliente"), 0, 1);
        cuadros.Add(Ui.Indicador("Anuladas", r.CantidadAnuladas.ToString(CultureInfo.CurrentCulture),
            r.CantidadAnuladas == 0 ? "ninguna" : Ui.Pesos(r.TotalAnulado),
            r.CantidadAnuladas == 0 ? null : Ui.Rojo), 1, 1);
        vistas.Add(cuadros);

        if (r.CantidadVentas == 0)
        {
            vistas.Add(Vacio("No hay ventas en este periodo."));
            return vistas;
        }

        if (r.TotalDescuentos > 0)
        {
            vistas.Add(Ui.Tarjeta(Ui.Etiqueta(
                $"Descuentos: {Ui.Pesos(r.TotalDescuentos)} en {Cantidad(r.VentasConDescuento, "venta", "ventas")}",
                14, color: Ui.TextoSuave), 12));
        }

        // Medios de pago.
        var mayorMedio = r.PorMetodoPago.Select(m => m.Total).DefaultIfEmpty(0).Max();
        vistas.Add(Seccion("Medios de pago", r.PorMetodoPago.OrderByDescending(m => m.Total).Select(m =>
            Ui.Fila(m.MetodoPago.Nombre(), Cantidad(m.CantidadVentas, "venta", "ventas"), Ui.Pesos(m.Total),
                Proporcion(m.Total, mayorMedio)))));

        // Un día: por hora. Varios días: por día.
        if (desde == hasta && r.PorHora is { Count: > 0 } horas)
        {
            var mayorHora = horas.Max(h => h.Total);
            vistas.Add(Seccion("Por hora", horas.Where(h => h.CantidadVentas > 0).OrderBy(h => h.Hora).Select(h =>
                Ui.Fila(Hora(h.Hora), Cantidad(h.CantidadVentas, "venta", "ventas"), Ui.Pesos(h.Total),
                    Proporcion(h.Total, mayorHora)))));
        }
        else if (desde != hasta && r.PorDia.Count > 0)
        {
            var mayorDia = r.PorDia.Max(d => d.Total);
            vistas.Add(Seccion("Por día", r.PorDia.OrderByDescending(d => d.Dia).Select(d =>
                Ui.Fila(Ui.Mayuscula(d.Dia.ToString("ddd d MMM", CultureInfo.CurrentCulture)),
                    $"{Cantidad(d.CantidadVentas, "venta", "ventas")} · ganancia {Ui.Pesos(d.Ganancia)}",
                    Ui.Pesos(d.Total), Proporcion(d.Total, mayorDia)))));
        }

        // Cajeros.
        if (r.PorCajero.Count > 0)
        {
            var mayorCajero = r.PorCajero.Max(c => c.Total);
            vistas.Add(Seccion("Cajeros", r.PorCajero.OrderByDescending(c => c.Total).Select(c =>
                Ui.Fila(c.NumeroCaja is { } caja ? $"{c.Cajero} · caja {caja}" : c.Cajero,
                    $"{Cantidad(c.CantidadVentas, "venta", "ventas")}" + (c.Anuladas > 0 ? $" · {c.Anuladas} anulada(s)" : ""),
                    Ui.Pesos(c.Total), Proporcion(c.Total, mayorCajero)))));
        }

        // Lo más vendido.
        var productos = r.Productos.OrderByDescending(p => p.Total).Take(10).ToList();
        if (productos.Count > 0)
        {
            var mayorProducto = productos[0].Total;
            vistas.Add(Seccion("Lo más vendido", productos.Select(p =>
                Ui.Fila(p.Nombre, $"{p.Cantidad:0.###} und · ganancia {Ui.Pesos(p.Ganancia)}", Ui.Pesos(p.Total),
                    Proporcion(p.Total, mayorProducto)))));
        }

        // Categorías.
        if (r.PorCategoria is { Count: > 1 } categorias)
        {
            var mayorCategoria = categorias.Max(c => c.Total);
            vistas.Add(Seccion("Categorías", categorias.OrderByDescending(c => c.Total).Take(8).Select(c =>
                Ui.Fila(c.Nombre, $"ganancia {Ui.Pesos(c.Ganancia)} ({c.MargenPorcentaje:0.#} %)", Ui.Pesos(c.Total),
                    Proporcion(c.Total, mayorCategoria)))));
        }

        if (r.ProductosSinVentas > 0)
        {
            vistas.Add(Ui.Tarjeta(Ui.Etiqueta(
                $"{r.ProductosSinVentas:N0} productos no se vendieron en este periodo.", 14, color: Ui.TextoSuave), 12)
                .Margen(0, 12, 0, 0));
        }
        return vistas;
    }

    private static double Proporcion(decimal valor, decimal mayor) => mayor <= 0 ? 0 : (double)(valor / mayor);

    private static string Cantidad(int n, string uno, string varios) => n == 1 ? $"1 {uno}" : $"{n:N0} {varios}";

    private static string Hora(int hora) => DateTime.Today.AddHours(hora).ToString("h tt", CultureInfo.CurrentCulture);
}

/// <summary>Los cierres de caja: quién cerró, cuánto vendió y si cuadró, faltó o sobró plata.</summary>
public sealed class PaginaCierres : PaginaReporte
{
    public PaginaCierres()
        : base("Cierres", [Periodo.HoyMismo, Periodo.Semana, Periodo.Treinta])
    {
    }

    protected override async Task<IReadOnlyList<View>> ConstruirAsync(DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        var cierres = (await App.Api.CierresAsync(desde, hasta, ct)).OrderByDescending(c => c.CerradoEl).ToList();
        if (cierres.Count == 0)
            return [Vacio("No hay cierres de caja en este periodo.")];

        var faltantes = cierres.Where(c => c.Diferencia < 0).ToList();
        var resumen = faltantes.Count == 0
            ? cierres.Count == 1 ? "1 cierre, sin faltante." : $"{cierres.Count} cierres, todos sin faltantes."
            : $"{(cierres.Count == 1 ? "1 cierre" : $"{cierres.Count} cierres")}. Faltó plata en {faltantes.Count}: {Ui.Pesos(-faltantes.Sum(c => c.Diferencia))} en total.";
        var vistas = new List<View>
        {
            Ui.Tarjeta(Ui.Etiqueta(resumen, 15, negrita: faltantes.Count > 0, color: faltantes.Count > 0 ? Ui.Rojo : Ui.Texto), 14),
        };
        vistas.AddRange(cierres.Select(Tarjeta));
        return vistas;
    }

    private static View Tarjeta(CierreResumenDto c)
    {
        var cultura = CultureInfo.CurrentCulture;
        var (textoDiferencia, color) = c.Diferencia switch
        {
            0 => ("Cuadró", Ui.Verde),
            < 0 => ($"Faltaron {Ui.Pesos(-c.Diferencia)}", Ui.Rojo),
            _ => ($"Sobraron {Ui.Pesos(c.Diferencia)}", Ui.AcentoFuerte),
        };

        var encabezado = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 10,
        };
        encabezado.Add(Ui.Etiqueta($"Caja {c.NumeroCaja} · {c.Cajero}", 16, negrita: true), 0);
        encabezado.Add(Ui.Etiqueta(textoDiferencia, 15, negrita: true, color: color), 1);

        var cerrado = c.CerradoEl.ToLocalTime();
        var contenido = new VerticalStackLayout { Spacing = 4 };
        contenido.Add(encabezado);
        contenido.Add(Ui.Etiqueta(
            $"{Ui.Mayuscula(cerrado.ToString("ddd d MMM", cultura))}, " +
            $"{c.AbiertoEl.ToLocalTime().ToString("h:mm tt", cultura)} a {cerrado.ToString("h:mm tt", cultura)}" +
            (c.CerradoPor is { Length: > 0 } por && por != c.Cajero ? $" · cerró {por}" : ""),
            13, color: Ui.TextoSuave));
        contenido.Add(Ui.Etiqueta($"Vendió {Ui.Pesos(c.TotalVentas)} en {(c.CantidadVentas == 1 ? "1 venta" : $"{c.CantidadVentas} ventas")}", 14).Margen(0, 4, 0, 0));
        contenido.Add(Ui.Etiqueta(
            $"Efectivo esperado {Ui.Pesos(c.EfectivoEsperado)} · contado {Ui.Pesos(c.EfectivoContado)}", 13, color: Ui.TextoSuave));
        if (!string.IsNullOrWhiteSpace(c.Observaciones))
        {
            var nota = Ui.Etiqueta($"«{c.Observaciones.Trim()}»", 13, color: Ui.TextoSuave);
            nota.FontAttributes = FontAttributes.Italic;
            contenido.Add(nota);
        }
        return Ui.Tarjeta(contenido, 14);
    }
}
