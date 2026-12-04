using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Movil.Paginas;

public sealed class PaginaResumen : PaginaReporte
{
    private OrdenProducto _orden;

    public PaginaResumen() : base("Ventas", [Periodo.HoyMismo, Periodo.Ayer, Periodo.Semana, Periodo.EsteMes, Periodo.MesPasado])
    {
    }

    protected override async Task<IReadOnlyList<View>> ConstruirAsync(DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        var principal = App.Api.ReporteVentasAsync(desde, hasta, ct);
        var anterior = desde == hasta
            ? CargarDatoOpcionalAsync<ReporteVentasDto>(async () =>
                await App.Api.ReporteVentasAsync(desde.AddDays(-7), desde.AddDays(-7), ct))
            : Task.FromResult<ReporteVentasDto?>(null);
        await Task.WhenAll((Task)principal, anterior);
        var r = await principal;
        var vistas = new List<View> { Resumen(r, await anterior), Indicadores(r) };
        if (r.CantidadVentas == 0)
        {
            vistas.Add(Vacio("No hay ventas en este periodo."));
            return vistas;
        }

        if (r.PorMetodoPago.Count > 0)
            vistas.Add(Seccion("Medios de pago", Pagos(r.PorMetodoPago)));
        if (desde == hasta && r.PorHora is { Count: > 0 } horas && horas.Any(h => h.CantidadVentas > 0))
        {
            var porHora = horas.ToDictionary(h => h.Hora);
            var conVentas = horas.Where(h => h.CantidadVentas > 0).ToArray();
            var inicio = conVentas.Min(h => h.Hora);
            var fin = conVentas.Max(h => h.Hora);
            var puntos = Enumerable.Range(inicio, fin - inicio + 1).Select(h =>
            {
                var dato = porHora.GetValueOrDefault(h);
                return new Punto(DiaHora(h), dato?.CantidadVentas ?? 0, dato?.Total ?? 0);
            });
            vistas.Add(Seccion("Por hora", Grafica(puntos.ToArray(), "Hora con más ventas")));
        }
        if (desde != hasta && r.PorDia.Count > 0)
        {
            var dias = r.PorDia.OrderBy(d => d.Dia).Select(d => new Punto(d.Dia.ToString("d MMM"), d.CantidadVentas, d.Total));
            vistas.Add(Seccion("Por día", Grafica(dias.ToArray(), "Día con más ventas")));
        }
        if (r.PorCajero.Count > 0)
            vistas.Add(Seccion("Cajeros", Cuadricula(r.PorCajero, Cajero)));
        if (r.Productos.Count > 0)
            vistas.Add(Clasificacion(r.Productos));
        if (r.PorCategoria is { Count: > 0 } categorias)
        {
            var total = categorias.Sum(c => c.Total);
            vistas.Add(Seccion("Categorías", Cuadricula(categorias.OrderByDescending(c => c.Total).Take(8).ToArray(),
                c => Categoria(c, total))));
        }
        if (r.ProductosSinVentas > 0)
            vistas.Add(Ui.Tarjeta(Ui.Etiqueta($"{r.ProductosSinVentas:N0} productos no se vendieron en este periodo.", 13,
                color: Ui.TextoSuave), 12));
        return vistas;
    }

    private static View Resumen(ReporteVentasDto r, ReporteVentasDto? anterior)
    {
        var contenido = new VerticalStackLayout { Spacing = 7 };
        contenido.Add(Ui.Etiqueta("VENDIDO", 12, true, EstiloReporte.TextoSobreOscuro));
        contenido.Add(EstiloReporte.Monto(r.TotalVentas, 36, Ui.Acento, 260));

        var vendidos = new FlexLayout { Wrap = FlexWrap.Wrap, AlignItems = FlexAlignItems.Center };
        var unidades = Ui.Etiqueta(EstiloReporte.Cantidad(r.CantidadVentas, "venta", "ventas"), 14, color: Colors.White);
        unidades.Margin = new Thickness(0, 0, 8, 0);
        vendidos.Children.Add(unidades);
        if (anterior is { TotalVentas: > 0 })
        {
            var cambio = Math.Round((r.TotalVentas - anterior.TotalVentas) * 100 / anterior.TotalVentas, 1);
            var texto = cambio == 0 ? "Igual al total de hace una semana"
                : $"{(cambio > 0 ? "↑" : "↓")} {Math.Abs(cambio):0.#} % vs. total de hace una semana";
            var positivo = cambio >= 0;
            var chip = Ui.Tarjeta(Ui.Etiqueta(texto, 12, true,
                positivo ? Color.FromArgb("#A3F4BF") : Color.FromArgb("#FFBEC4")), 0);
            chip.Padding = new Thickness(8, 3);
            chip.BackgroundColor = Color.FromArgb(positivo ? "#164329" : "#55272B");
            chip.StrokeThickness = 0;
            vendidos.Children.Add(chip);
        }
        contenido.Add(vendidos);
        contenido.Add(EstiloReporte.Separador(Color.FromArgb("#504641")));

        var ganancia = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(0.72, GridUnitType.Star)) },
        };
        ganancia.Add(new VerticalStackLayout
        {
            Children =
            {
                Ui.Etiqueta(r.CobraIva ? "GANANCIA SIN IVA" : "GANANCIA", 12, true, EstiloReporte.TextoSobreOscuro),
                EstiloReporte.Monto(r.Ganancia, 26,
                    r.Ganancia < 0 ? EstiloReporte.RojoSobreOscuro : EstiloReporte.VerdeSobreOscuro, 144),
            },
        }, 0);
        var margen = Ui.Etiqueta($"{r.MargenPorcentaje:0.#} % de lo vendido{(r.CobraIva ? " sin IVA" : "")}",
            12, color: EstiloReporte.TextoSobreOscuro);
        margen.HorizontalTextAlignment = TextAlignment.End;
        margen.VerticalOptions = LayoutOptions.Center;
        ganancia.Add(margen, 1);
        contenido.Add(ganancia);
        return EstiloReporte.Resumen(contenido);
    }

    private static View Indicadores(ReporteVentasDto r)
    {
        var fila = new Grid
        {
            ColumnSpacing = 7,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
        };
        fila.Add(Indicador("Promedio", EstiloReporte.Monto(r.TicketPromedio, 18, ancho: 77), "por venta"), 0);
        fila.Add(Indicador("Anuladas", Ui.Etiqueta($"{r.CantidadAnuladas:N0}", 18, true,
            r.CantidadAnuladas > 0 ? EstiloReporte.RojoTexto : Ui.Texto), Ui.Pesos(r.TotalAnulado)), 1);
        fila.Add(Indicador("Descuentos", EstiloReporte.Monto(r.TotalDescuentos, 18, ancho: 77),
            $"en {EstiloReporte.Cantidad(r.VentasConDescuento, "venta", "ventas")}"), 2);
        return fila;
    }

    private static View Indicador(string nombre, Label valor, string detalle) => Ui.Tarjeta(new VerticalStackLayout
    {
        Spacing = 2,
        Children = { Ui.Etiqueta(nombre, 12, color: Ui.TextoSuave), valor, Ui.Etiqueta(detalle, 11, color: Ui.TextoSuave) },
    }, 9);

    private static View Pagos(IReadOnlyList<VentasPorMetodoDto> pagos)
    {
        var medios = pagos.OrderByDescending(m => m.Total).ToArray();
        var positivos = medios.Where(m => m.Total > 0).ToArray();
        var total = medios.Sum(m => m.Total);
        var cuerpo = new VerticalStackLayout { Spacing = 7 };
        if (positivos.Length > 0)
        {
            var barra = new Grid { HeightRequest = 13, ColumnSpacing = 2 };
            for (var i = 0; i < positivos.Length; i++)
            {
                var medio = positivos[i];
                barra.ColumnDefinitions.Add(new ColumnDefinition(new GridLength((double)medio.Total, GridUnitType.Star)));
                barra.Add(new BoxView { Color = ColorPago(medio.MetodoPago) }, i);
            }
            SemanticProperties.SetDescription(barra, "Distribución de lo vendido por medio de pago");
            cuerpo.Add(barra);
        }

        foreach (var medio in medios)
        {
            var fila = new Grid
            {
                ColumnSpacing = 7,
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto),
                },
            };
            fila.Add(new Border
            {
                BackgroundColor = ColorPago(medio.MetodoPago),
                WidthRequest = 10,
                HeightRequest = 10,
                VerticalOptions = LayoutOptions.Center,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 3 },
            }, 0);
            var nombre = medio.MetodoPago switch
            {
                MetodoPago.Transferencia => "Transferencia",
                MetodoPago.Tarjeta => "Tarjeta",
                _ => medio.MetodoPago.Nombre(),
            };
            fila.Add(new VerticalStackLayout
            {
                Children = { Ui.Etiqueta(nombre, 13), Ui.Etiqueta(EstiloReporte.Cantidad(medio.CantidadVentas, "venta", "ventas"),
                    11, color: Ui.TextoSuave) },
            }, 1);
            var porcentaje = Ui.Etiqueta(total <= 0 ? "0 %" : $"{medio.Total * 100 / total:0.#} %", 12, color: Ui.TextoSuave);
            porcentaje.VerticalOptions = LayoutOptions.Center;
            fila.Add(porcentaje, 2);
            var monto = EstiloReporte.Monto(medio.Total, 15, ancho: 96);
            monto.VerticalOptions = LayoutOptions.Center;
            fila.Add(monto, 3);
            if (medio != medios[0])
                cuerpo.Add(EstiloReporte.Separador());
            cuerpo.Add(fila);
        }
        return Ui.Tarjeta(cuerpo, 13);
    }

    internal static Color ColorPago(MetodoPago medio) => medio switch
    {
        MetodoPago.Efectivo => Ui.Acento,
        MetodoPago.Transferencia => Ui.Oscuro,
        MetodoPago.Nequi => Color.FromArgb("#746D81"),
        MetodoPago.Credito => Color.FromArgb("#B64B24"),
        MetodoPago.Tarjeta => Color.FromArgb("#BDB29B"),
        MetodoPago.Daviplata => Color.FromArgb("#B95767"),
        _ => Ui.TextoSuave,
    };

    private sealed record Punto(string Nombre, int Ventas, decimal Total);

    private static View Grafica(IReadOnlyList<Punto> puntos, string destacado)
    {
        var fuerte = puntos.OrderByDescending(p => p.Ventas).ThenByDescending(p => p.Total).First();
        var maximo = Math.Max(1, fuerte.Ventas);
        var columnas = new HorizontalStackLayout { Spacing = 4 };
        foreach (var punto in puntos)
        {
            var dato = Ui.Etiqueta(punto.Ventas > 0 ? $"{punto.Ventas:N0}" : "", 11, true);
            dato.HorizontalTextAlignment = TextAlignment.Center;
            var barra = new Border
            {
                HeightRequest = Math.Max(3, punto.Ventas * 86d / maximo),
                WidthRequest = 19,
                StrokeThickness = 0,
                BackgroundColor = punto.Ventas == 0 ? Ui.Borde : punto == fuerte ? Ui.Acento : Color.FromArgb("#E9C6A4"),
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(5, 5, 1, 1) },
                HorizontalOptions = LayoutOptions.Center,
            };
            var eje = Ui.Etiqueta(punto.Nombre, 10, color: Ui.TextoSuave);
            eje.HorizontalTextAlignment = TextAlignment.Center;
            var columna = new VerticalStackLayout
            {
                WidthRequest = 51,
                Spacing = 3,
                VerticalOptions = LayoutOptions.End,
                Children = { dato, barra, eje },
            };
            SemanticProperties.SetDescription(columna,
                $"{punto.Nombre}, {EstiloReporte.Cantidad(punto.Ventas, "venta", "ventas")}, {Ui.Pesos(punto.Total)}");
            columnas.Add(columna);
        }
        var deslizar = new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = columnas };
        return Ui.Tarjeta(new VerticalStackLayout
        {
            Spacing = 5,
            Children =
            {
                deslizar, EstiloReporte.Separador(),
                Ui.Etiqueta($"{destacado}: {fuerte.Nombre} · {Ui.Pesos(fuerte.Total)} · " +
                    EstiloReporte.Cantidad(fuerte.Ventas, "venta", "ventas"), 12, color: Ui.TextoSuave),
            },
        }, 13);
    }

    private static string DiaHora(int hora) => DateTime.Today.AddHours(hora).ToString("h tt", CultureInfo.CurrentCulture);

    private static Border Cajero(VentasPorCajeroDto cajero)
    {
        var cabecera = new Grid
        {
            ColumnSpacing = 7,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
        };
        cabecera.Add(EstiloReporte.Persona(cajero.Cajero, Ui.AcentoSuave), 0);
        cabecera.Add(new VerticalStackLayout
        {
            Children = { Ui.Etiqueta(cajero.Cajero, 14, true),
                Ui.Etiqueta(cajero.NumeroCaja is { } n ? $"Caja {n}" : "", 11, color: Ui.TextoSuave) },
        }, 1);
        var anuladas = cajero.Anuladas > 0 ? $" · {EstiloReporte.Cantidad(cajero.Anuladas, "anulada", "anuladas")}" : "";
        return Ui.Tarjeta(new VerticalStackLayout
        {
            Spacing = 5,
            Children =
            {
                cabecera, EstiloReporte.Monto(cajero.Total, 21, ancho: 130),
                Ui.Etiqueta(EstiloReporte.Cantidad(cajero.CantidadVentas, "venta", "ventas") + anuladas, 12, color: Ui.TextoSuave),
            },
        }, 10);
    }

    private static Border Categoria(VentasPorCategoriaDto categoria, decimal total)
    {
        var ganancia = categoria.Ganancia < 0 ? EstiloReporte.RojoTexto : EstiloReporte.VerdeTexto;
        return Ui.Tarjeta(new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                Ui.Etiqueta(categoria.Nombre, 14, true), EstiloReporte.Monto(categoria.Total, 19, ancho: 125),
                Ui.Etiqueta(total > 0 ? $"{categoria.Total * 100 / total:0.#} % de las ventas" : "", 11, color: Ui.TextoSuave),
                Ui.Etiqueta($"Ganancia {Ui.Pesos(categoria.Ganancia)} ({categoria.MargenPorcentaje:0.#} %)", 12, color: ganancia),
            },
        }, 10);
    }

    private View Clasificacion(IReadOnlyList<ProductoVendidoDto> productos)
    {
        const int inicial = 5;
        var cuantos = inicial;
        var titulo = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
        };
        var mas = Ui.BotonTexto("");
        mas.TextColor = Color.FromArgb("#9A4628");
        titulo.Add(Ui.Titulo("Lo más vendido"), 0);
        titulo.Add(mas, 1);

        var filas = new VerticalStackLayout { Spacing = 7 };
        var filtros = new HorizontalStackLayout { Spacing = 5 };
        foreach (var (orden, texto) in new[] { (OrdenProducto.Total, "Por plata"), (OrdenProducto.Cantidad, "Por cantidad"),
            (OrdenProducto.Ganancia, "Por ganancia") })
        {
            var filtro = Ui.Pastilla(texto);
            filtro.FontSize = 12;
            filtro.Padding = new Thickness(10, 0);
            filtros.Add(filtro);
            filtro.Clicked += (_, _) =>
            {
                _orden = orden;
                cuantos = inicial;
                Actualizar();
            };
        }
        mas.Clicked += (_, _) =>
        {
            cuantos = cuantos >= productos.Count ? inicial : Math.Min(cuantos + 15, productos.Count);
            Actualizar();
        };
        Actualizar();
        var controles = new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = filtros,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never };
        return new VerticalStackLayout
        {
            Children = { titulo, Ui.Tarjeta(new VerticalStackLayout { Spacing = 10, Children = { filas, controles } }, 13) },
        };

        decimal Valor(ProductoVendidoDto p) => _orden switch
        {
            OrdenProducto.Cantidad => p.Cantidad,
            OrdenProducto.Ganancia => p.Ganancia,
            _ => p.Total,
        };

        void Actualizar()
        {
            for (var i = 0; i < filtros.Count; i++)
                Ui.Marcar((Button)filtros[i], (int)_orden == i);
            mas.IsVisible = productos.Count > inicial;
            mas.Text = cuantos >= productos.Count ? "Ver menos" : productos.Count - cuantos <= 15
                ? $"Ver los {productos.Count}" : "Ver más";
            var visibles = productos.OrderByDescending(Valor).ThenBy(p => p.Nombre).Take(cuantos).ToArray();
            var maximo = Math.Max(0m, Valor(visibles[0]));
            filas.Clear();
            for (var i = 0; i < visibles.Length; i++)
            {
                if (i > 0)
                    filas.Add(EstiloReporte.Separador());
                var p = visibles[i];
                filas.Add(FilaProducto(p, TextoValor(p), i + 1, maximo > 0 ? Math.Clamp((double)(Valor(p) / maximo), 0d, 1d) : 0));
            }
        }

        string TextoValor(ProductoVendidoDto p) => _orden switch
        {
            OrdenProducto.Cantidad => $"{p.Cantidad:0.###}",
            OrdenProducto.Ganancia => Ui.Pesos(p.Ganancia),
            _ => Ui.Pesos(p.Total),
        };
    }

    private static View FilaProducto(ProductoVendidoDto p, string valor, int posicion, double proporcion)
    {
        var numero = Ui.Tarjeta(Ui.Etiqueta($"{posicion}", 12, true, posicion == 1 ? Ui.Acento : Ui.Texto), 5);
        numero.BackgroundColor = posicion == 1 ? Ui.Oscuro : Ui.Fondo;
        numero.VerticalOptions = LayoutOptions.Start;
        var fila = new Grid
        {
            ColumnSpacing = 7,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
        };
        var barra = new Grid
        {
            HeightRequest = 4,
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(proporcion, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1 - proporcion, GridUnitType.Star)),
            },
            BackgroundColor = Ui.Borde,
        };
        barra.Add(new BoxView { Color = Ui.Acento }, 0);
        fila.Add(numero, 0);
        fila.Add(new VerticalStackLayout
        {
            Spacing = 3,
            Children =
            {
                Ui.Etiqueta(p.Nombre, 14, true),
                Ui.Etiqueta($"Cantidad {p.Cantidad:0.###} · ganancia {Ui.Pesos(p.Ganancia)}", 11, color: Ui.TextoSuave),
                barra,
            },
        }, 1);
        var monto = Ui.Etiqueta(valor, Math.Min(15, 150d / Math.Max(1, valor.Length)), true);
        monto.VerticalOptions = LayoutOptions.Center;
        fila.Add(monto, 2);
        return fila;
    }

    private static View Seccion(string titulo, View vista) =>
        new VerticalStackLayout { Children = { Ui.Titulo(titulo), vista } };

    private static Grid Cuadricula<T>(IReadOnlyList<T> datos, Func<T, View> tarjeta)
    {
        var grid = new Grid
        {
            ColumnSpacing = 8, RowSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
        };
        for (var i = 0; i < datos.Count; i++)
        {
            if (i % 2 == 0)
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Add(tarjeta(datos[i]), i % 2, i / 2);
        }
        return grid;
    }

    private enum OrdenProducto { Total, Cantidad, Ganancia }
}
