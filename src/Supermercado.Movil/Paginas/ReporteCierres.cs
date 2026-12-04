using Microsoft.Maui.Controls.Shapes;
using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Turnos;

namespace Supermercado.Movil.Paginas;

public sealed class PaginaCierres : PaginaReporte
{
    private Estado? _filtro;

    public PaginaCierres() : base("Cierres", [Periodo.HoyMismo, Periodo.Semana, Periodo.Treinta])
    {
    }

    protected override async Task<IReadOnlyList<View>> ConstruirAsync(DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        var historico = App.Api.CierresAsync(desde, hasta, ct);
        var activo = CargarDatoOpcionalAsync<TurnoDto>(() => App.Api.TurnoAbiertoDelUsuarioAsync(ct));
        await Task.WhenAll(historico, activo);
        var cierres = (await historico).OrderByDescending(c => c.CerradoEl).ToArray();
        var faltaron = cierres.Where(c => c.Diferencia < 0).ToArray();
        var sobraron = cierres.Where(c => c.Diferencia > 0).ToArray();
        var cuadraron = cierres.Length - faltaron.Length - sobraron.Length;

        var vistas = new List<View> { Resumen(cierres, faltaron, sobraron, cuadraron) };
        if (await activo is { Abierto: true } turno)
            vistas.Add(TurnoAbierto(turno));
        if (cierres.Length == 0)
            vistas.Add(Vacio("No hay cierres de caja en este periodo."));
        else
            vistas.Add(ListaFiltrada(cierres, faltaron.Length, sobraron.Length, cuadraron, desde != hasta));
        return vistas;
    }

    private static View Resumen(IReadOnlyList<CierreResumenDto> cierres, IReadOnlyList<CierreResumenDto> faltantes,
        IReadOnlyList<CierreResumenDto> sobrantes, int cuadraron)
    {
        var faltante = -faltantes.Sum(c => c.Diferencia);
        var total = EstiloReporte.Monto(cierres.Sum(c => c.TotalVentas), 22, Ui.Acento, 121);
        total.HorizontalTextAlignment = TextAlignment.End;
        var vendido = Ui.Etiqueta("Vendido en cierres", 11, color: EstiloReporte.TextoSobreOscuro);
        vendido.HorizontalTextAlignment = TextAlignment.End;
        var mensaje = faltantes.Count > 0
            ? $"Faltó en {EstiloReporte.Cantidad(faltantes.Count, "cierre", "cierres")} · {Ui.Pesos(faltante).Replace(' ', '\u00a0')}"
            : cierres.Count == 0 ? "Periodo sin cierres" : "Sin faltantes";
        var titulo = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(0.75, GridUnitType.Star)) },
        };
        titulo.Add(new VerticalStackLayout
        {
            Spacing = 3,
            Children =
            {
                Ui.Etiqueta(EstiloReporte.Cantidad(cierres.Count, "cierre de caja", "cierres de caja").ToUpperInvariant(), 11,
                    true, EstiloReporte.TextoSobreOscuro),
                Ui.Etiqueta(mensaje, 14, true, faltantes.Count > 0 ? EstiloReporte.RojoSobreOscuro : Colors.White),
            },
        }, 0);
        titulo.Add(new VerticalStackLayout { Children = { vendido, total } }, 1);

        var resultados = new Grid
        {
            ColumnSpacing = 7,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
        };
        resultados.Add(Resultado(Estado.Cuadro, cuadraron, 0m), 0);
        resultados.Add(Resultado(Estado.Sobro, sobrantes.Count, sobrantes.Sum(c => c.Diferencia)), 1);
        resultados.Add(Resultado(Estado.Falto, faltantes.Count, faltante), 2);
        return EstiloReporte.Resumen(new VerticalStackLayout { Spacing = 11, Children = { titulo, resultados } });
    }

    private static View Resultado(Estado estado, int cantidad, decimal monto)
    {
        var (texto, fondo, color) = Presentacion(estado);
        var tarjeta = Ui.Tarjeta(new VerticalStackLayout
        {
            Spacing = 1,
            Children = { Ui.Etiqueta($"{cantidad:N0}", 22, true, color),
                Ui.Etiqueta(texto, 12, color: Ui.Texto), EstiloReporte.Monto(monto, 14, color, 68) },
        }, 8);
        tarjeta.BackgroundColor = fondo;
        tarjeta.StrokeThickness = 0;
        return tarjeta;
    }

    private static View TurnoAbierto(TurnoDto turno)
    {
        var fila = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
        };
        fila.Add(new Border
        {
            WidthRequest = 16,
            HeightRequest = 16,
            BackgroundColor = Ui.Verde,
            Stroke = Color.FromArgb("#AFECC8"),
            StrokeThickness = 3,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            VerticalOptions = LayoutOptions.Center,
        }, 0);
        fila.Add(new VerticalStackLayout
        {
            Spacing = 3,
            Children =
            {
                Ui.Etiqueta("Tu turno abierto", 15, true),
                Ui.Etiqueta($"Caja {turno.NumeroCaja} · {turno.Cajero} · desde {EstiloReporte.Hora(turno.AbiertoEl)}",
                    12, color: Ui.TextoSuave),
            },
        }, 1);
        var tarjeta = Ui.Tarjeta(fila, 12);
        tarjeta.BackgroundColor = Color.FromArgb("#EDFAF2");
        tarjeta.Stroke = Color.FromArgb("#B6E8CA");
        return tarjeta;
    }

    private View ListaFiltrada(CierreResumenDto[] cierres, int faltaron, int sobraron, int cuadraron, bool mostrarFecha)
    {
        var filtros = new HorizontalStackLayout { Spacing = 6 };
        var tarjetas = new VerticalStackLayout { Spacing = 9 };
        (Estado? Estado, string Nombre, int Cantidad)[] opciones =
        [
            (null, "Todos", cierres.Length), (Estado.Falto, "Faltó", faltaron),
            (Estado.Sobro, "Sobró", sobraron), (Estado.Cuadro, "Cuadró", cuadraron),
        ];
        foreach (var (estado, nombre, cantidad) in opciones)
        {
            var boton = Ui.Pastilla($"{nombre} {cantidad:N0}");
            boton.FontSize = 12;
            boton.Padding = new Thickness(10, 0);
            boton.Clicked += (_, _) =>
            {
                _filtro = estado;
                AplicarFiltro();
            };
            filtros.Add(boton);
        }
        AplicarFiltro();
        return new VerticalStackLayout
        {
            Spacing = 9,
            Children =
            {
                new ScrollView
                {
                    Orientation = ScrollOrientation.Horizontal,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
                    Content = filtros,
                },
                tarjetas,
            },
        };

        void AplicarFiltro()
        {
            for (var i = 0; i < opciones.Length; i++)
                Ui.Marcar((Button)filtros[i], opciones[i].Estado == _filtro);
            tarjetas.Clear();
            foreach (var cierre in cierres)
                if (_filtro is null || Clasificar(cierre.Diferencia) == _filtro)
                    tarjetas.Add(TarjetaCierre(cierre, mostrarFecha));
            if (tarjetas.Count == 0)
                tarjetas.Add(Vacio("No hay cierres con este resultado en el periodo."));
        }
    }

    private View TarjetaCierre(CierreResumenDto c, bool mostrarFecha)
    {
        var (texto, fondo, color) = Presentacion(Clasificar(c.Diferencia));
        var ficha = new VerticalStackLayout { Spacing = 9, Padding = new Thickness(11) };
        var encabezado = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto),
            },
        };
        var abierto = c.AbiertoEl.ToLocalTime();
        var cerrado = c.CerradoEl.ToLocalTime();
        var fechaInicio = abierto.Date != cerrado.Date ? $"{abierto:dd MMM} " : "";
        var fechaFin = mostrarFecha || abierto.Date != cerrado.Date ? $"{cerrado:dd MMM} · " : "";
        var informacion = new VerticalStackLayout
        {
            Spacing = 2,
            Children =
            {
                Ui.Etiqueta(c.Cajero, 15, true),
                Ui.Etiqueta($"Caja {c.NumeroCaja}", 12, color: Ui.TextoSuave),
                Ui.Etiqueta($"{fechaFin}{fechaInicio}{EstiloReporte.Hora(c.AbiertoEl)} – {EstiloReporte.Hora(c.CerradoEl)}", 11,
                    color: Ui.TextoSuave),
            },
        };
        encabezado.Add(EstiloReporte.Persona(c.Cajero, Ui.AcentoSuave), 0);
        encabezado.Add(informacion, 1);
        var estado = Ui.Tarjeta(Ui.Etiqueta(texto, 12, true, color), 0);
        estado.Padding = new Thickness(8, 2);
        estado.BackgroundColor = fondo;
        estado.StrokeThickness = 0;
        estado.HorizontalOptions = LayoutOptions.End;
        var diferencia = Ui.Etiqueta(EstiloReporte.Diferencia(c.Diferencia), 16, true, color);
        diferencia.HorizontalTextAlignment = TextAlignment.End;
        encabezado.Add(new VerticalStackLayout { Spacing = 3, Children = { estado, diferencia } }, 2);
        ficha.Add(encabezado);

        var valores = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
        };
        valores.Add(Metrica("Vendió", c.TotalVentas, EstiloReporte.Cantidad(c.CantidadVentas, "venta", "ventas")), 0);
        valores.Add(Metrica("Esperado", c.EfectivoEsperado), 1);
        valores.Add(Metrica("Contado", c.EfectivoContado), 2);
        var caja = Ui.Tarjeta(valores, 8);
        caja.BackgroundColor = Ui.Fondo;
        caja.StrokeThickness = 0;
        ficha.Add(caja);
        if (!string.IsNullOrWhiteSpace(c.Observaciones))
        {
            var nota = Ui.Tarjeta(Ui.Etiqueta($"Obs. {c.Observaciones.Trim()}", 12, color: color), 8);
            nota.BackgroundColor = fondo;
            nota.StrokeThickness = 0;
            ficha.Add(nota);
        }

        var detalle = Ui.BotonTexto("Ver detalle");
        detalle.HorizontalOptions = LayoutOptions.End;
        detalle.TextColor = Color.FromArgb("#914624");
        detalle.HeightRequest = 40;
        detalle.Clicked += async (_, _) =>
        {
            detalle.IsEnabled = false;
            try { await Navigation.PushAsync(new PaginaDetalleCierre(c)); }
            finally { detalle.IsEnabled = true; }
        };
        ficha.Add(detalle);
        var fila = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(5), new ColumnDefinition(GridLength.Star) },
        };
        fila.Add(new BoxView { Color = color }, 0);
        fila.Add(ficha, 1);
        return new Border
        {
            Stroke = Ui.Borde,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            BackgroundColor = Ui.Superficie,
            Content = fila,
        };
    }

    private static View Metrica(string titulo, decimal monto, string? detalle = null)
    {
        var columna = new VerticalStackLayout { Spacing = 2 };
        columna.Add(Ui.Etiqueta(titulo, 11, color: Ui.TextoSuave));
        columna.Add(EstiloReporte.Monto(monto, 15, ancho: 73));
        if (detalle is not null)
            columna.Add(Ui.Etiqueta(detalle, 10, color: Ui.TextoSuave));
        return columna;
    }

    private static Estado Clasificar(decimal diferencia) => diferencia switch
    {
        < 0 => Estado.Falto,
        > 0 => Estado.Sobro,
        _ => Estado.Cuadro,
    };

    private static (string Texto, Color Fondo, Color Color) Presentacion(Estado estado) => estado switch
    {
        Estado.Falto => ("Faltó", EstiloReporte.RojoClaro, EstiloReporte.RojoTexto),
        Estado.Sobro => ("Sobró", EstiloReporte.AmarilloClaro, EstiloReporte.AmarilloTexto),
        _ => ("Cuadró", EstiloReporte.VerdeClaro, EstiloReporte.VerdeTexto),
    };

    private enum Estado { Falto, Sobro, Cuadro }
}
