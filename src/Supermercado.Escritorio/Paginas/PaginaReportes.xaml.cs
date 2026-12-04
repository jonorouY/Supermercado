using System.Globalization;
using System.IO;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ClosedXML.Excel;
using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Paginas;

/// <summary>
/// Reportes para el dueño (Ctrl+R, solo administrador), entre dos fechas: resumen con tendencia por día y por hora,
/// productos (con margen), medios de pago y cajeros, IVA por tarifa y cierres de caja. Se exporta a Excel.
/// </summary>
public partial class PaginaReportes : UserControl, IPagina
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly ClienteApi _api;
    private readonly ConsultasPagina _consultas = new();
    private ReporteVentasDto? _reporte;
    private ReporteVentasDto? _anterior; // el periodo de igual duración justo antes, para comparar
    private IReadOnlyList<CierreResumenDto> _cierres = [];
    private bool _ocupado;
    private bool _poniendoFechas;

    // Orden de la tabla de productos.
    private string _ordenProductos = "vendido";

    private void Distribucion_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        FilaDatos1.Columns = FilaDatos2.Columns = e.NewSize.Width < 850 ? 3 : 5;
        var bajo = e.NewSize.Height < 470;
        TituloReportes.FontSize = bajo ? 28 : 38;
        AyudaReportes.Visibility = bajo ? Visibility.Collapsed : Visibility.Visible;
    }

    public PaginaReportes(ClienteApi api)
    {
        InitializeComponent();
        // Si el negocio no cobra IVA, el IVA no aparece en los reportes: ni la pestaña ni los datos.
        if (!AjustesPrograma.CobraIva)
        {
            PestanaIva.Visibility = Visibility.Collapsed;
            TextoAtajoPestanas.Text = "Ctrl+1…5";
        }
        _api = api;
        Loaded += (_, _) =>
        {
            if (_reporte is not null)
                return;
            Rango7.IsChecked = true; // dispara la carga de los últimos 7 días
        };
    }

    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.Today);

    // ───────────────────────────── IPagina ─────────────────────────────

    public bool ManejarTecla(KeyEventArgs e)
    {
        if (_ocupado)
            return true;

        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        switch (e.Key)
        {
            case Key.Enter when !CajaBuscarProducto.IsKeyboardFocusWithin:
                Lanzar(VerAsync);
                return true;
            case Key.E when ctrl:
                Exportar(soloIva: false);
                return true;
            case >= Key.D1 and <= Key.D6 when ctrl:
            {
                var pestanas = new[] { PestanaResumen, PestanaProductos, PestanaCategorias, PestanaMedios, PestanaIva, PestanaCierres }
                    .Where(p => p.Visibility == Visibility.Visible).ToArray();
                if (e.Key - Key.D1 < pestanas.Length)
                    pestanas[e.Key - Key.D1].IsChecked = true;
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>Hace la tarea larga de una tecla después de marcarla como usada (los errores llegan al aviso general).</summary>
    private static async void Lanzar(Func<Task> tarea) => await tarea();

    public bool PuedeSalir() => true;

    public void AlSalir() => _consultas.Cancelar();

    public void Enfocar()
    {
        if (!_consultas.Canceladas)
            Focus();
    }

    // ───────────────────────────── Fechas ─────────────────────────────

    private async void Ver_Click(object sender, RoutedEventArgs e) => await VerAsync();

    private void Exportar_Click(object sender, RoutedEventArgs e) => Exportar(soloIva: false);

    private void ExportarIva_Click(object sender, RoutedEventArgs e) => Exportar(soloIva: true);

    private async void Rango_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string rango })
            return;
        var hoy = Hoy;
        var inicioMes = new DateOnly(hoy.Year, hoy.Month, 1);
        var (desde, hasta) = rango switch
        {
            "ayer" => (hoy.AddDays(-1), hoy.AddDays(-1)),
            "7dias" => (hoy.AddDays(-6), hoy),
            "mes" => (inicioMes, hoy),
            "mespasado" => (inicioMes.AddMonths(-1), inicioMes.AddDays(-1)),
            "anio" => (new DateOnly(hoy.Year, 1, 1), hoy),
            _ => (hoy, hoy),
        };
        PonerFechas(desde, hasta);
        await VerAsync();
    }

    /// <summary>Si se cambia una fecha a mano, ya no está escogido ningún atajo.</summary>
    private void Fecha_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_poniendoFechas)
            RangoOtro.IsChecked = true;
    }

    private void PonerFechas(DateOnly desde, DateOnly hasta)
    {
        _poniendoFechas = true;
        FechaDesde.SelectedDate = desde.ToDateTime(TimeOnly.MinValue);
        FechaHasta.SelectedDate = hasta.ToDateTime(TimeOnly.MinValue);
        _poniendoFechas = false;
    }

    private void Pestana_Checked(object sender, RoutedEventArgs e)
    {
        if (PanelResumen is null)
            return; // todavía se está construyendo la página
        PanelResumen.Visibility = Visible(PestanaResumen);
        PanelProductos.Visibility = Visible(PestanaProductos);
        PanelCategorias.Visibility = Visible(PestanaCategorias);
        PanelMedios.Visibility = Visible(PestanaMedios);
        PanelIva.Visibility = Visible(PestanaIva);
        PanelCierres.Visibility = Visible(PestanaCierres);

        static Visibility Visible(RadioButton pestana) => pestana.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // ───────────────────────────── Cargar ─────────────────────────────

    private async Task VerAsync()
    {
        if (_ocupado || _consultas.Canceladas)
            return;
        if (FechaDesde.SelectedDate is not { } d || FechaHasta.SelectedDate is not { } h)
        {
            MostrarError("Escoja las dos fechas.");
            return;
        }
        var desde = DateOnly.FromDateTime(d);
        var hasta = DateOnly.FromDateTime(h);
        if (RangoReporte.Revisar(desde, hasta) is { } error)
        {
            MostrarError(error);
            return;
        }

        _ocupado = true;
        TextoMensaje.Text = "";
        TextoCargando.Visibility = Visibility.Visible;
        try
        {
            var reporte = await _api.ReporteVentasAsync(desde, hasta, _consultas.Token);
            _consultas.Token.ThrowIfCancellationRequested();
            var cierres = await _api.ReporteCierresAsync(desde, hasta, _consultas.Token);
            _consultas.Token.ThrowIfCancellationRequested();

            // El periodo anterior de la misma duración (para "▲ 8 % vs. 7 días anteriores"). Si falla, no se compara.
            var dias = hasta.DayNumber - desde.DayNumber + 1;
            ReporteVentasDto? anterior;
            try
            {
                anterior = await _api.ReporteVentasAsync(desde.AddDays(-dias), desde.AddDays(-1), _consultas.Token);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
            {
                anterior = null;
            }

            if (_consultas.Canceladas)
                return;

            _reporte = reporte;
            _cierres = cierres;
            _anterior = anterior;
            TextoSubtitulo.Text = (desde == hasta
                    ? "El " + desde.ToString("dddd d 'de' MMMM 'de' yyyy", Colombia)
                    : $"Del {desde.ToString("dddd d 'de' MMMM", Colombia)} al {hasta.ToString("dddd d 'de' MMMM 'de' yyyy", Colombia)}")
                + " · todas las cajas";
            MostrarTodo();
        }
        catch (OperationCanceledException) when (_consultas.Canceladas)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            if (!_consultas.Canceladas)
                MostrarError("No se pudo traer el reporte: " + ex.Message);
        }
        finally
        {
            TextoCargando.Visibility = Visibility.Collapsed;
            _ocupado = false;
        }
    }

    private void MostrarTodo()
    {
        if (_reporte is not { } r)
            return;
        MostrarResumen(r);
        MostrarProductos();
        MostrarCategorias(r);
        MostrarMedios(r);
        MostrarIva(r);
        MostrarCierres();
    }

    // ───────────────────────────── Resumen ─────────────────────────────

    private void MostrarResumen(ReporteVentasDto r)
    {
        var dias = r.Hasta.DayNumber - r.Desde.DayNumber + 1;
        var contra = dias == 1 ? "vs. el día anterior" : $"vs. {dias} días anteriores";
        var a = _anterior;

        FilaDatos1.Children.Clear();
        FilaDatos1.Children.Add(Dato("Total vendido", Pesos(r.TotalVentas), oscuro: true,
            cambio: Cambio(r.TotalVentas, a?.TotalVentas, contra)));
        FilaDatos1.Children.Add(Dato("Ventas", r.CantidadVentas.ToString("N0", Colombia),
            cambio: Cambio(r.CantidadVentas, a?.CantidadVentas, null)));
        FilaDatos1.Children.Add(Dato("Ticket promedio", Pesos(r.TicketPromedio),
            cambio: Cambio(r.TicketPromedio, a?.TicketPromedio, null)));
        FilaDatos1.Children.Add(Dato(AjustesPrograma.CobraIva ? "Ganancia sin IVA" : "Ganancia", Pesos(r.Ganancia), cambio: Cambio(r.Ganancia, a?.Ganancia, null)));
        FilaDatos1.Children.Add(Dato("Margen", r.MargenPorcentaje.ToString("0.#", Colombia) + " %",
            cambio: a is null || a.TotalVentas == 0 ? null
                : (r.MargenPorcentaje - a.MargenPorcentaje, $"{Math.Abs(r.MargenPorcentaje - a.MargenPorcentaje):0.#} puntos")));

        FilaDatos2.Children.Clear();
        FilaDatos2.Children.Add(Dato("Costo de lo vendido", Pesos(r.CostoTotal), pequeno: true));
        if (AjustesPrograma.CobraIva)
        {
            FilaDatos2.Children.Add(Dato("Subtotal sin IVA", Pesos(r.Subtotal), pequeno: true));
            FilaDatos2.Children.Add(Dato("IVA", Pesos(r.TotalIva), pequeno: true));
        }
        FilaDatos2.Children.Add(Dato($"Descuentos dados ({r.VentasConDescuento} ventas)", Pesos(r.TotalDescuentos), pequeno: true));
        FilaDatos2.Children.Add(Dato($"Anuladas ({r.CantidadAnuladas}, no suman)", Pesos(r.TotalAnulado), pequeno: true));

        // Tendencia: por día; si el periodo es largo, por mes.
        var porMes = dias > 62;
        var puntos = porMes
            ? r.PorDia.GroupBy(x => new DateOnly(x.Dia.Year, x.Dia.Month, 1))
                .Select(g => (Fecha: g.Key, Total: g.Sum(x => x.Total), Etiqueta: g.Key.ToString("MMM", Colombia)))
                .ToList()
            : Enumerable.Range(0, dias).Select(i => r.Desde.AddDays(i))
                .Select(f => (Fecha: f, Total: r.PorDia.FirstOrDefault(x => x.Dia == f)?.Total ?? 0m,
                    Etiqueta: dias <= 14 ? f.ToString("ddd", Colombia).TrimEnd('.') : f.Day.ToString(Colombia)))
                .ToList();
        TituloTendencia.Text = porMes ? "TENDENCIA POR MES" : "TENDENCIA POR DÍA";
        var mejor = puntos.Count == 0 ? -1 : puntos.IndexOf(puntos.MaxBy(p => p.Total));
        GraficoDias.Content = Barras(puntos.Select(p => (p.Etiqueta, p.Total)).ToList(), mejor, conValores: puntos.Count <= 14);
        TextoMejorDia.Text = mejor < 0 || puntos[mejor].Total == 0 ? "Sin ventas en el periodo."
            : porMes ? $"El mejor mes fue {puntos[mejor].Fecha.ToString("MMMM", Colombia)} ({Pesos(puntos[mejor].Total)})."
            : $"El mejor día fue el {puntos[mejor].Fecha.ToString("dddd d", Colombia)} ({Pesos(puntos[mejor].Total)}).";

        // Ventas por hora: de la primera a la última hora con ventas.
        var horas = r.PorHora ?? [];
        if (horas.Count == 0)
        {
            GraficoHoras.Content = null;
            TextoHoraPico.Text = "Sin ventas en el periodo.";
        }
        else
        {
            var desdeHora = horas.Min(x => x.Hora);
            var hastaHora = horas.Max(x => x.Hora);
            var barras = Enumerable.Range(desdeHora, hastaHora - desdeHora + 1)
                .Select(hh => (Etiqueta: Hora(hh), Valor: (decimal)(horas.FirstOrDefault(x => x.Hora == hh)?.CantidadVentas ?? 0)))
                .ToList();
            var pico = horas.MaxBy(x => x.CantidadVentas)!;
            GraficoHoras.Content = Barras(barras, pico.Hora - desdeHora, conValores: false);
            TextoHoraPico.Inlines.Clear();
            TextoHoraPico.Inlines.Add("Hora pico: ");
            TextoHoraPico.Inlines.Add(new System.Windows.Documents.Run($"{Hora(pico.Hora)} a {Hora((pico.Hora + 1) % 24)}")
                { FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("Texto") });
            TextoHoraPico.Inlines.Add($" ({pico.CantidadVentas} ventas). Sirve para saber cuándo abrir otra caja.");
        }

        // Tabla por día.
        TablaDias.Content = Tabla(
            [new("DÍA", Estrella(1.2)), new("VENTAS", Estrella(0.8), Derecha), new("TOTAL", Estrella(1.2), Derecha), new("GANANCIA", Estrella(1.2), Derecha)],
            r.PorDia.Select(x => (IReadOnlyList<UIElement>)[
                Texto(x.Dia.ToString("ddd dd/MM", Colombia)),
                Texto(x.CantidadVentas.ToString("N0", Colombia)),
                Texto(Pesos(x.Total), negrita: true),
                Texto(Pesos(x.Ganancia))]).ToList(),
            total: [Texto("Total", negrita: true), Texto(r.CantidadVentas.ToString("N0", Colombia), negrita: true),
                Texto(Pesos(r.TotalVentas), negrita: true), Texto(Pesos(r.Ganancia), negrita: true)],
            alto: 40, margen: 16);
    }

    private static string Hora(int hora) => hora switch { 0 => "12a", 12 => "12p", < 12 => $"{hora}a", _ => $"{hora - 12}p" };

    /// <summary>Cambio frente al periodo anterior: (diferencia, texto como "8 %").</summary>
    private static (decimal Diferencia, string Texto)? Cambio(decimal actual, decimal? anterior, string? sufijo)
    {
        if (anterior is not { } antes || antes == 0)
            return null;
        var porcentaje = (actual - antes) * 100 / Math.Abs(antes);
        return (porcentaje, $"{Math.Abs(porcentaje):0} %" + (sufijo is null ? "" : " " + sufijo));
    }

    /// <summary>Tarjeta de un dato (Total vendido, Ventas...). La oscura lleva el valor en naranja.</summary>
    private Border Dato(string titulo, string valor, bool oscuro = false, bool pequeno = false, (decimal Diferencia, string Texto)? cambio = null)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = titulo, FontSize = 14,
            Foreground = (Brush)FindResource(oscuro ? "TextoMenu" : "TextoSuave"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        panel.Children.Add(new TextBlock
        {
            Text = valor, FontSize = pequeno ? 24 : 30, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 2, 0, 0),
            Foreground = (Brush)FindResource(oscuro ? "Acento" : "Texto"),
        });
        if (cambio is { } c)
        {
            var sube = c.Diferencia >= 0;
            panel.Children.Add(new TextBlock
            {
                Text = (sube ? "▲ " : "▼ ") + c.Texto, FontSize = 13, FontWeight = FontWeights.SemiBold,
                Foreground = sube ? new SolidColorBrush(Color.FromRgb(0x3C, 0xC4, 0x7A)) : (Brush)FindResource("Rojo"),
            });
        }
        return new Border
        {
            Style = (Style)FindResource("Tarjeta"),
            Margin = new Thickness(7, 0, 7, 0),
            Padding = new Thickness(20, pequeno ? 14 : 18, 20, pequeno ? 14 : 18),
            Background = (Brush)FindResource(oscuro ? "Oscuro" : "Superficie"),
            BorderBrush = (Brush)FindResource(oscuro ? "Oscuro" : "Borde"),
            Child = panel,
        };
    }

    // ───────────────────────────── Productos ─────────────────────────────

    private void BuscarProducto_TextChanged(object sender, TextChangedEventArgs e) => MostrarProductos();

    private void MostrarProductos()
    {
        if (_reporte is not { } r)
            return;

        var filtro = CajaBuscarProducto.Text.Trim();
        var conPuesto = r.Productos.Select((p, i) => (Puesto: i + 1, Producto: p));
        if (filtro.Length > 0)
            conPuesto = conPuesto.Where(x => x.Producto.Nombre.Contains(filtro, StringComparison.CurrentCultureIgnoreCase)
                                             || x.Producto.CodigoBarras.Contains(filtro, StringComparison.OrdinalIgnoreCase));
        conPuesto = _ordenProductos switch
        {
            "codigo" => conPuesto.OrderBy(x => x.Producto.CodigoBarras),
            "producto" => conPuesto.OrderBy(x => x.Producto.Nombre, StringComparer.CurrentCultureIgnoreCase),
            "cantidad" => conPuesto.OrderByDescending(x => x.Producto.Cantidad),
            "ganancia" => conPuesto.OrderByDescending(x => x.Producto.Ganancia),
            "margen" => conPuesto.OrderByDescending(x => Margen(x.Producto)),
            _ => conPuesto.OrderBy(x => x.Puesto),
        };
        var lista = conPuesto.ToList();
        var maximo = r.Productos.Count == 0 ? 0 : r.Productos.Max(p => p.Total);

        TablaProductos.Content = Tabla(
            [
                new("#", new GridLength(46)),
                new("CÓDIGO", Estrella(1.4), Orden: "codigo"),
                new("PRODUCTO", Estrella(2.4), Orden: "producto"),
                new("CANTIDAD", Estrella(0.8), Derecha, "cantidad"),
                new("VENDIDO", Estrella(2.0), Derecha, "vendido"),
                new("GANANCIA", Estrella(1.1), Derecha, "ganancia"),
                new("MARGEN", Estrella(0.9), Derecha, "margen"),
            ],
            lista.Select(x =>
            {
                var p = x.Producto;
                var margen = Margen(p);
                return (IReadOnlyList<UIElement>)[
                    Texto(x.Puesto.ToString(Colombia), suave: true),
                    Texto(p.CodigoBarras, suave: true, mono: true),
                    Texto(p.Nombre, negrita: true),
                    Texto(p.Cantidad.ToString("0.###", Colombia)),
                    BarraConValor(p.Total, maximo),
                    Texto(Pesos(p.Ganancia)),
                    Pastilla($"{margen:0.0} %", margen < 20 ? "RojoSuave" : margen < 35 ? "Chip" : "ExitoSuave",
                        margen < 20 ? "Rojo" : margen < 35 ? "Texto" : "Exito"),
                ];
            }).ToList(),
            ordenActual: _ordenProductos,
            alOrdenar: orden =>
            {
                _ordenProductos = orden;
                MostrarProductos();
            },
            vacio: filtro.Length > 0 ? "Ningún producto del reporte coincide con la búsqueda." : "No se vendió ningún producto en el periodo.");

        // Los 5 más vendidos: qué parte de todo lo vendido son.
        var top = r.Productos.Take(5).ToList();
        var parte = r.TotalVentas == 0 ? 0 : top.Sum(p => p.Total) * 100 / r.TotalVentas;
        TextoTop5.Text = $"{parte:0} %";
        TextoTop5Detalle.Text = $"de todo lo vendido en el periodo: {Pesos(top.Sum(p => p.Total))} de {Pesos(r.TotalVentas)}.";
        BarraTop5.Content = BarraApilada(top.Select((p, i) => (p.Total, Tono(i), (string?)null))
            .Append((Math.Max(0, r.TotalVentas - top.Sum(p => p.Total)), (Brush)FindResource("Chip"), null)).ToList(), alto: 14);

        // Margen bajo: entre los 20 que más venden, los que dejan menos del 20 %.
        ListaMargenBajo.Children.Clear();
        var bajos = r.Productos.Take(20).Where(p => p.Total > 0 && Margen(p) < 20).OrderBy(Margen).Take(4).ToList();
        if (bajos.Count == 0)
            ListaMargenBajo.Children.Add(Texto("Ninguno de los que más se venden tiene margen bajo.", suave: true, tamano: 14));
        foreach (var p in bajos)
        {
            var fila = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var pastilla = Pastilla($"{Margen(p):0.0} %", "RojoSuave", "Rojo");
            DockPanel.SetDock(pastilla, Dock.Right);
            fila.Children.Add(pastilla);
            fila.Children.Add(Texto(p.Nombre, tamano: 16));
            ListaMargenBajo.Children.Add(fila);
        }

        // Productos activos que no se vendieron.
        ListaSinVentas.Children.Clear();
        var ejemplos = r.EjemplosSinVentas ?? [];
        TextoSinVentas.Text = r.ProductosSinVentas switch
        {
            0 => "Todos los productos activos se vendieron al menos una vez.",
            1 => "1 producto activo no se vendió ni una vez.",
            var n => $"{n} productos activos no se vendieron ni una vez.",
        };
        const int Mostrar = 6;
        foreach (var nombre in ejemplos.Take(Mostrar))
            ListaSinVentas.Children.Add(Chip(nombre));
        if (r.ProductosSinVentas > Mostrar)
            ListaSinVentas.Children.Add(Chip($"+ {r.ProductosSinVentas - Mostrar} más"));
    }

    private static decimal Margen(ProductoVendidoDto p) => p.MargenPorcentaje;

    private Border Chip(string texto) => new()
    {
        Background = (Brush)FindResource("Chip"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4, 10, 4),
        Margin = new Thickness(0, 0, 6, 6),
        Child = new TextBlock { Text = texto, FontSize = 13 },
    };

    /// <summary>Barra horizontal pequeña con el valor al lado (columna "Vendido").</summary>
    private FrameworkElement BarraConValor(decimal valor, decimal maximo)
    {
        var fila = new DockPanel();
        var texto = Texto(Pesos(valor), negrita: true);
        texto.Width = 100;
        texto.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(texto, Dock.Right);
        fila.Children.Add(texto);
        var barra = BarraApilada([(valor, (Brush)FindResource("Acento"), null), (Math.Max(0, maximo - valor), (Brush)FindResource("Chip"), null)], alto: 7);
        barra.Width = 110;
        barra.HorizontalAlignment = HorizontalAlignment.Right;
        barra.Margin = new Thickness(0, 0, 10, 0);
        fila.Children.Add(barra);
        return fila;
    }

    // ───────────────────────────── Categorías ─────────────────────────────

    private void MostrarCategorias(ReporteVentasDto r)
    {
        var categorias = (r.PorCategoria ?? []).OrderByDescending(c => c.Total).ToList();
        var total = categorias.Sum(c => c.Total);
        var maximo = categorias.Count == 0 ? 0 : categorias.Max(c => c.Total);
        // Los colores: naranjas de más a menos para las primeras; gris para "Sin categoría".
        Brush Color(int i, VentasPorCategoriaDto c) => c.CategoriaId is null ? (Brush)FindResource("BordeFuerte") : Tono(i);

        TablaCategorias.Content = Tabla(
            [
                new("CATEGORÍA", Estrella(2.2)),
                new("PRODUCTOS", Estrella(0.8), Derecha),
                new("UNIDADES", Estrella(0.8), Derecha),
                new("VENDIDO", Estrella(2.0), Derecha),
                new("PARTE", Estrella(0.7), Derecha),
                new("GANANCIA", Estrella(1.1), Derecha),
                new("MARGEN", Estrella(0.9), Derecha),
            ],
            categorias.Select((c, i) =>
            {
                var nombre = new StackPanel { Orientation = Orientation.Horizontal };
                nombre.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = Color(i, c), Margin = new Thickness(0, 0, 10, 0) });
                nombre.Children.Add(Texto(c.Nombre, negrita: c.CategoriaId is not null, suave: c.CategoriaId is null));
                var margen = c.MargenPorcentaje;
                return (IReadOnlyList<UIElement>)[
                    nombre,
                    Texto(c.Productos.ToString("N0", Colombia), suave: true),
                    Texto(c.Cantidad.ToString("#,0.###", Colombia)),
                    BarraConValor(c.Total, maximo),
                    Texto(total == 0 ? "0 %" : $"{c.Total * 100 / total:0.0} %", suave: true),
                    Texto(Pesos(c.Ganancia)),
                    Pastilla($"{margen:0.0} %", margen < 20 ? "RojoSuave" : margen < 35 ? "Chip" : "ExitoSuave",
                        margen < 20 ? "Rojo" : margen < 35 ? "Texto" : "Exito"),
                ];
            }).ToList(),
            total: [Texto("Total", negrita: true), Texto(categorias.Sum(c => c.Productos).ToString("N0", Colombia), negrita: true),
                Texto(categorias.Sum(c => c.Cantidad).ToString("#,0.###", Colombia), negrita: true), Texto(Pesos(total), negrita: true),
                Texto("100 %", negrita: true), Texto(Pesos(categorias.Sum(c => c.Ganancia)), negrita: true), new TextBlock()],
            vacio: "No se vendió nada en el periodo.");

        // La que más vende (sin contar "Sin categoría").
        var top = categorias.FirstOrDefault(c => c.CategoriaId is not null);
        TextoCategoriaTop.Text = top?.Nombre ?? "—";
        TextoCategoriaTopDetalle.Text = top is null
            ? "Ningún producto vendido tiene categoría. Se ponen en Productos (F8)."
            : $"{Pesos(top.Total)} vendidos, {(total == 0 ? 0 : top.Total * 100 / total):0} % de todo. {top.Productos} producto(s) distintos.";

        // Reparto: las 5 primeras y el resto junto.
        const int Mostrar = 5;
        var partes = categorias.Take(Mostrar).Select((c, i) => (c.Total, Color(i, c), c.Nombre)).ToList();
        var resto = categorias.Skip(Mostrar).Sum(c => c.Total);
        if (resto > 0)
            partes.Add((resto, (Brush)FindResource("Chip"), $"Otras {categorias.Count - Mostrar}"));
        BarraCategorias.Content = total == 0 ? null : BarraApilada(partes.Select(p => (p.Total, p.Item2, (string?)null)).ToList(), alto: 16);
        LeyendaCategorias.Children.Clear();
        foreach (var (valor, color, nombre) in partes)
        {
            var fila = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var porcentaje = Texto(total == 0 ? "0 %" : $"{valor * 100 / total:0.0} %", suave: true, tamano: 14);
            DockPanel.SetDock(porcentaje, Dock.Right);
            fila.Children.Add(porcentaje);
            fila.Children.Add(new Border { Width = 11, Height = 11, CornerRadius = new CornerRadius(3), Background = color, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            fila.Children.Add(Texto(nombre, tamano: 14));
            LeyendaCategorias.Children.Add(fila);
        }

        // Mejor margen (de las que venden algo).
        var mejor = categorias.Where(c => c.CategoriaId is not null && c.Total > 0).OrderByDescending(c => c.MargenPorcentaje).FirstOrDefault();
        TextoMejorMargen.Text = mejor?.Nombre ?? "—";
        PastillaMejorMargen.Content = mejor is null ? null : Pastilla($"{mejor.MargenPorcentaje:0.0} %", "ExitoSuave", "Exito");

        // Lo vendido sin categoría.
        var sin = categorias.FirstOrDefault(c => c.CategoriaId is null);
        AvisoSinCategoria.Visibility = sin is null || total == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (sin is not null && total > 0)
            TextoSinCategoria.Text = $"{sin.Total * 100 / total:0} % de lo vendido ({Pesos(sin.Total)}) es de {sin.Productos} producto(s) sin categoría. " +
                                     "Se les pone en Productos (F8) para que este reporte diga más.";
    }

    // ───────────────────────────── Medios de pago y cajeros ─────────────────────────────

    private void MostrarMedios(ReporteVentasDto r)
    {
        var medios = r.PorMetodoPago.ToList();
        var total = medios.Sum(m => m.Total);
        var porcentajes = medios.Select(m => total == 0 ? 0 : m.Total * 100 / total).ToList();

        DibujarTorta(medios.Select(m => (m.Total, ColorMedio(m.MetodoPago))).ToList());
        TextoTortaTotal.Text = PesosCortos(total);
        TextoTortaVentas.Text = $"{r.CantidadVentas:N0} ventas";
        LeyendaTorta.Children.Clear();
        for (var i = 0; i < medios.Count; i++)
        {
            var fila = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 5) };
            fila.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = ColorMedio(medios[i].MetodoPago), Margin = new Thickness(0, 0, 10, 0) });
            fila.Children.Add(Texto(medios[i].MetodoPago.Nombre(), tamano: 16));
            fila.Children.Add(Texto($"   {porcentajes[i]:0.0} %", negrita: true, tamano: 16));
            LeyendaTorta.Children.Add(fila);
        }

        TablaMedios.Content = Tabla(
            [new("MEDIO", Estrella(2.2)), new("VENTAS", Estrella(0.8), Derecha), new("TOTAL", Estrella(1.2), Derecha), new("%", Estrella(0.8), Derecha)],
            medios.Select((m, i) =>
            {
                var nombre = new StackPanel { Orientation = Orientation.Horizontal };
                nombre.Children.Add(new Border { Width = 11, Height = 11, CornerRadius = new CornerRadius(2), Background = ColorMedio(m.MetodoPago), Margin = new Thickness(0, 0, 10, 0) });
                nombre.Children.Add(Texto(m.MetodoPago.Nombre()));
                return (IReadOnlyList<UIElement>)[nombre, Texto(m.CantidadVentas.ToString("N0", Colombia)),
                    Texto(Pesos(m.Total), negrita: true), Texto($"{porcentajes[i]:0.0} %", suave: true)];
            }).ToList(),
            total: [Texto("Total", negrita: true), Texto(r.CantidadVentas.ToString("N0", Colombia), negrita: true),
                Texto(Pesos(total), negrita: true), Texto("100 %", suave: true)],
            vacio: "Sin ventas en el periodo.", alto: 40, margen: 16);

        // Cajeros.
        var cajeros = r.PorCajero.ToList();
        TablaCajeros.Content = Tabla(
            [new("CAJERO", Estrella(2.2)), new("VENTAS", Estrella(0.8), Derecha), new("TOTAL", Estrella(1.3), Derecha),
                new("TICKET PROM.", Estrella(1.1), Derecha), new("ANULADAS", Estrella(0.9), Derecha)],
            cajeros.Select(c => (IReadOnlyList<UIElement>)[
                Persona(c.Cajero, c.NumeroCaja is { } caja ? $"Caja {caja}" : null),
                Texto(c.CantidadVentas.ToString("N0", Colombia)),
                Texto(Pesos(c.Total), negrita: true),
                Texto(Pesos(c.TicketPromedio)),
                Texto(c.Anuladas.ToString(Colombia), color: c.Anuladas > 0 ? "Rojo" : null)]).ToList(),
            vacio: "Sin ventas en el periodo.", alto: 50, margen: 16);

        ComparacionCajeros.Children.Clear();
        var maximo = cajeros.Count == 0 ? 0 : cajeros.Max(c => c.Total);
        foreach (var c in cajeros)
        {
            var titulo = new DockPanel { Margin = new Thickness(0, 10, 0, 6) };
            var valor = Texto(Pesos(c.Total));
            DockPanel.SetDock(valor, Dock.Right);
            titulo.Children.Add(valor);
            titulo.Children.Add(Texto(c.Cajero, negrita: true));
            ComparacionCajeros.Children.Add(titulo);
            ComparacionCajeros.Children.Add(BarraApilada([(c.Total, (Brush)FindResource("Acento"), null),
                (Math.Max(0, maximo - c.Total), (Brush)FindResource("Chip"), null)], alto: 12));
        }

        TextoMediosPorCajero.Inlines.Clear();
        TextoMediosPorCajero.Inlines.Add(new System.Windows.Documents.Run("Medios de pago por cajero: ") { FontWeight = FontWeights.Bold });
        TextoMediosPorCajero.Inlines.Add(cajeros.Count == 0 ? "sin ventas." : string.Join("; ", cajeros.Select(c =>
            $"{c.Cajero} recibió " + string.Join(", ", (c.PorMetodoPago ?? []).Select(m => $"{Pesos(m.Total)} en {m.MetodoPago.Nombre().ToLower(Colombia)}"))))
            + ".");
    }

    private Brush ColorMedio(MetodoPago medio) => medio switch
    {
        MetodoPago.Efectivo => new SolidColorBrush(Color.FromRgb(0xE5, 0x88, 0x4F)),
        MetodoPago.Tarjeta => new SolidColorBrush(Color.FromRgb(0xF5, 0xB9, 0x93)),
        MetodoPago.Nequi => (Brush)FindResource("Oscuro"),
        MetodoPago.Daviplata => new SolidColorBrush(Color.FromRgb(0x9E, 0x8E, 0x80)),
        MetodoPago.Transferencia => new SolidColorBrush(Color.FromRgb(0xC9, 0xBD, 0xB1)),
        MetodoPago.Credito => new SolidColorBrush(Color.FromRgb(0xC2, 0x61, 0x1F)),
        _ => (Brush)FindResource("BordeFuerte"),
    };

    /// <summary>Tonos naranja para los 5 primeros (del más fuerte al más suave).</summary>
    private static Brush Tono(int i) => new SolidColorBrush(i switch
    {
        0 => Color.FromRgb(0xE5, 0x88, 0x4F),
        1 => Color.FromRgb(0xEC, 0x9A, 0x66),
        2 => Color.FromRgb(0xF2, 0xAE, 0x83),
        3 => Color.FromRgb(0xF6, 0xC3, 0xA2),
        _ => Color.FromRgb(0xF9, 0xD6, 0xBF),
    });

    /// <summary>Dibuja la torta (anillo) con un pedazo por medio de pago.</summary>
    private void DibujarTorta(IReadOnlyList<(decimal Valor, Brush Color)> partes)
    {
        Torta.Children.Clear();
        const double Radio = 105, Grosor = 38;
        var total = partes.Sum(p => p.Valor);
        if (total <= 0)
        {
            Torta.Children.Add(Anillo((Brush)FindResource("Chip")));
            return;
        }

        var angulo = -90.0;
        foreach (var (valor, color) in partes.Where(p => p.Valor > 0))
        {
            var barrido = (double)(valor / total) * 360;
            if (barrido >= 359.99)
            {
                Torta.Children.Add(Anillo(color));
                return;
            }
            Torta.Children.Add(new System.Windows.Shapes.Path { Fill = color, Data = Pedazo(angulo, barrido) });
            angulo += barrido;
        }

        Ellipse Anillo(Brush color)
        {
            var anillo = new Ellipse { Width = Radio * 2 - Grosor, Height = Radio * 2 - Grosor, Stroke = color, StrokeThickness = Grosor };
            Canvas.SetLeft(anillo, Grosor / 2);
            Canvas.SetTop(anillo, Grosor / 2);
            return anillo;
        }

        static Geometry Pedazo(double inicio, double barrido)
        {
            Point En(double radio, double grados)
            {
                var rad = grados * Math.PI / 180;
                return new Point(Radio + radio * Math.Cos(rad), Radio + radio * Math.Sin(rad));
            }
            var interior = Radio - Grosor;
            var grande = barrido > 180;
            var figura = new PathFigure { StartPoint = En(Radio, inicio), IsClosed = true };
            figura.Segments.Add(new ArcSegment(En(Radio, inicio + barrido), new Size(Radio, Radio), 0, grande, SweepDirection.Clockwise, true));
            figura.Segments.Add(new LineSegment(En(interior, inicio + barrido), true));
            figura.Segments.Add(new ArcSegment(En(interior, inicio), new Size(interior, interior), 0, grande, SweepDirection.Counterclockwise, true));
            return new PathGeometry([figura]);
        }
    }

    /// <summary>Nombre con un círculo y su inicial (tabla de cajeros).</summary>
    private FrameworkElement Persona(string nombre, string? detalle)
    {
        var fila = new StackPanel { Orientation = Orientation.Horizontal };
        var circulo = new Grid { Width = 30, Height = 30, Margin = new Thickness(0, 0, 10, 0) };
        circulo.Children.Add(new Ellipse { Fill = (Brush)FindResource("AcentoSuave") });
        circulo.Children.Add(new TextBlock
        {
            Text = nombre.Trim() is { Length: > 0 } n ? n[..1].ToUpper(Colombia) : "?", FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("AcentoTexto"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        fila.Children.Add(circulo);
        fila.Children.Add(Texto(nombre, negrita: true));
        if (detalle is not null)
            fila.Children.Add(Texto("  " + detalle, suave: true, tamano: 13));
        return fila;
    }

    // ───────────────────────────── IVA ─────────────────────────────

    private void MostrarIva(ReporteVentasDto r)
    {
        var tarifas = r.PorIva.OrderByDescending(i => i.Porcentaje).ToList();
        var baseTotal = tarifas.Sum(i => i.Base);
        var ivaTotal = tarifas.Sum(i => i.Iva);
        var total = tarifas.Sum(i => i.Total);

        FilaDatosIva.Children.Clear();
        FilaDatosIva.Children.Add(Dato("IVA a declarar", Pesos(ivaTotal), oscuro: true));
        FilaDatosIva.Children.Add(Dato("Base gravable total", Pesos(baseTotal)));
        FilaDatosIva.Children.Add(Dato("Total vendido", Pesos(total)));

        TablaIva.Content = Tabla(
            [new("TARIFA", Estrella(2.2)), new("BASE", Estrella(1.2), Derecha), new("IVA", Estrella(1.2), Derecha), new("TOTAL", Estrella(1.2), Derecha)],
            tarifas.Select((i, n) =>
            {
                var nombre = new StackPanel { Orientation = Orientation.Horizontal };
                nombre.Children.Add(new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(3), Background = ColorTarifa(n, i.Porcentaje), Margin = new Thickness(0, 0, 10, 0) });
                nombre.Children.Add(Texto(i.Porcentaje == 0 ? "0 % (excluido / exento)" : $"{i.Porcentaje:0.##} %", negrita: true, tamano: 16));
                return (IReadOnlyList<UIElement>)[nombre, Texto(Pesos(i.Base), tamano: 16), Texto(Pesos(i.Iva), negrita: true, tamano: 16), Texto(Pesos(i.Total), tamano: 16)];
            }).ToList(),
            total: [Texto("Total", negrita: true, tamano: 16), Texto(Pesos(baseTotal), negrita: true, tamano: 16),
                Texto(Pesos(ivaTotal), negrita: true, tamano: 16), Texto(Pesos(total), negrita: true, tamano: 16)],
            vacio: "Sin ventas en el periodo.", alto: 46, margen: 16);

        BarraIva.Content = total == 0 ? null : BarraApilada(tarifas.Select((i, n) => (i.Total, ColorTarifa(n, i.Porcentaje),
            (string?)$"{i.Porcentaje:0.##} · {i.Total * 100 / total:0.0} %")).ToList(), alto: 44);

        // Bimestres del año de la fecha final (la declaración de IVA en Colombia suele ser bimestral).
        var anio = r.Hasta.Year;
        TextoBimestres.Text = $"Escoja el bimestre de {anio} sin poner las fechas a mano.";
        BotonesBimestre.Children.Clear();
        string[] nombres = ["Ene–Feb", "Mar–Abr", "May–Jun", "Jul–Ago", "Sep–Oct", "Nov–Dic"];
        for (var b = 0; b < 6; b++)
        {
            var desde = new DateOnly(anio, b * 2 + 1, 1);
            var hasta = desde.AddMonths(2).AddDays(-1);
            var escogido = r.Desde == desde && r.Hasta == hasta;
            var boton = new Button
            {
                Content = nombres[b], Margin = new Thickness(4), Padding = new Thickness(6, 8, 6, 8), Focusable = false, BorderThickness = new Thickness(0),
                Background = (Brush)FindResource(escogido ? "Oscuro" : "Chip"),
                Foreground = escogido ? Brushes.White : (Brush)FindResource("Texto"),
                IsEnabled = desde <= Hoy,
            };
            boton.Click += async (_, _) =>
            {
                PonerFechas(desde, hasta);
                RangoOtro.IsChecked = true;
                await VerAsync();
            };
            BotonesBimestre.Children.Add(boton);
        }
    }

    private Brush ColorTarifa(int posicion, decimal porcentaje) => porcentaje == 0
        ? (Brush)FindResource("BordeFuerte")
        : posicion == 0 ? new SolidColorBrush(Color.FromRgb(0xE5, 0x88, 0x4F)) : new SolidColorBrush(Color.FromRgb(0xF5, 0xB9, 0x93));

    // ───────────────────────────── Cierres ─────────────────────────────

    private void MostrarCierres()
    {
        var cierres = _cierres;
        var exactos = cierres.Count(c => c.Diferencia == 0);
        var faltante = cierres.Where(c => c.Diferencia < 0).Sum(c => c.Diferencia);
        var sobrante = cierres.Where(c => c.Diferencia > 0).Sum(c => c.Diferencia);

        FilaDatosCierres.Children.Clear();
        FilaDatosCierres.Children.Add(Dato("CIERRES", cierres.Count.ToString(Colombia)));
        FilaDatosCierres.Children.Add(Dato("CUADRARON EXACTO", $"{exactos} de {cierres.Count}"));
        var falto = Dato("FALTANTE TOTAL", (faltante < 0 ? "-" : "") + Pesos(Math.Abs(faltante)));
        falto.Background = (Brush)FindResource("RojoSuave");
        ((TextBlock)((StackPanel)falto.Child).Children[1]).Foreground = (Brush)FindResource("Rojo");
        FilaDatosCierres.Children.Add(falto);
        var sobro = Dato("SOBRANTE TOTAL", "+" + Pesos(sobrante));
        sobro.Background = (Brush)FindResource("ExitoSuave");
        ((TextBlock)((StackPanel)sobro.Child).Children[1]).Foreground = (Brush)FindResource("Exito");
        FilaDatosCierres.Children.Add(sobro);

        TablaCierres.Content = Tabla(
            [
                new("TURNO", Estrella(0.7)), new("CAJA", Estrella(0.5)), new("CAJERO", Estrella(1)), new("CERRÓ", Estrella(1.7)),
                new("VENTAS", Estrella(0.7), Derecha), new("VENDIDO", Estrella(1.1), Derecha), new("ESPERADO", Estrella(1.1), Derecha),
                new("CONTADO", Estrella(1.1), Derecha), new("DIFERENCIA", Estrella(1.2), Derecha), new("OBSERVACIONES", Estrella(1.6)),
            ],
            cierres.Select(c => (IReadOnlyList<UIElement>)[
                Texto("#" + c.TurnoId, negrita: true),
                Texto(c.NumeroCaja.ToString(Colombia)),
                Texto(c.Cajero),
                Texto(c.CerradoEl.ToLocalTime().ToString("dd/MM/yyyy h:mm tt", Colombia), tamano: 14),
                Texto(c.CantidadVentas.ToString("N0", Colombia)),
                Texto(Pesos(c.TotalVentas)),
                Texto(Pesos(c.EfectivoEsperado)),
                Texto(Pesos(c.EfectivoContado)),
                c.Diferencia == 0 ? Pastilla("Cuadró $ 0", "Chip", "Texto")
                    : c.Diferencia < 0 ? Pastilla("-" + Pesos(-c.Diferencia), "RojoSuave", "Rojo")
                    : Pastilla("+" + Pesos(c.Diferencia), "ExitoSuave", "Exito"),
                Texto(c.Observaciones ?? "", suave: true, tamano: 14)]).ToList(),
            fondoFila: i => cierres[i].Diferencia < 0 ? new SolidColorBrush(Color.FromRgb(0xFE, 0xF6, 0xF6)) : null,
            vacio: "No se hicieron cierres de caja en el periodo.", alto: 46, margen: 16);

        // Diferencias por turno: barras a la izquierda (faltó) o a la derecha (sobró).
        GraficoDiferencias.Children.Clear();
        var encabezado = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        encabezado.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        encabezado.ColumnDefinitions.Add(new ColumnDefinition());
        encabezado.ColumnDefinitions.Add(new ColumnDefinition());
        encabezado.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        var falta = Texto("faltó  ", suave: true, tamano: 12);
        falta.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(falta, 1);
        var sobra = Texto("  sobró", suave: true, tamano: 12);
        Grid.SetColumn(sobra, 2);
        encabezado.Children.Add(falta);
        encabezado.Children.Add(sobra);
        GraficoDiferencias.Children.Add(encabezado);

        var maximo = cierres.Count == 0 ? 0 : cierres.Max(c => Math.Abs(c.Diferencia));
        foreach (var c in cierres)
        {
            var fila = new Grid { Height = 30 };
            fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            fila.ColumnDefinitions.Add(new ColumnDefinition());
            fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });
            fila.ColumnDefinitions.Add(new ColumnDefinition());
            fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            fila.Children.Add(Texto("#" + c.TurnoId, negrita: true, tamano: 14));

            var linea = new Border { Background = (Brush)FindResource("BordeFuerte") };
            Grid.SetColumn(linea, 2);
            fila.Children.Add(linea);

            if (c.Diferencia != 0 && maximo > 0)
            {
                var parte = (double)(Math.Abs(c.Diferencia) / maximo);
                var mitad = new Grid { Margin = new Thickness(0, 6, 0, 6) };
                mitad.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Diferencia < 0 ? 1 - parte : parte, GridUnitType.Star) });
                mitad.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Diferencia < 0 ? parte : 1 - parte, GridUnitType.Star) });
                var barra = new Border
                {
                    Background = new SolidColorBrush(c.Diferencia < 0 ? Color.FromRgb(0xF2, 0x6B, 0x6B) : Color.FromRgb(0x4A, 0xD3, 0x82)),
                    CornerRadius = new CornerRadius(3),
                };
                Grid.SetColumn(barra, c.Diferencia < 0 ? 1 : 0);
                mitad.Children.Add(barra);
                Grid.SetColumn(mitad, c.Diferencia < 0 ? 1 : 3);
                fila.Children.Add(mitad);
            }

            var valor = Texto(c.Diferencia == 0 ? "$ 0" : (c.Diferencia < 0 ? "-" : "+") + Pesos(Math.Abs(c.Diferencia)),
                negrita: c.Diferencia != 0, suave: c.Diferencia == 0, tamano: 14,
                color: c.Diferencia < 0 ? "Rojo" : c.Diferencia > 0 ? "Exito" : null);
            valor.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(valor, 4);
            fila.Children.Add(valor);
            GraficoDiferencias.Children.Add(fila);
        }

        TextoCierresPorCajero.Inlines.Clear();
        TextoCierresPorCajero.Inlines.Add(new System.Windows.Documents.Run("Por cajero: ") { FontWeight = FontWeights.Bold });
        TextoCierresPorCajero.Inlines.Add(cierres.Count == 0 ? "sin cierres." : string.Join(" · ", cierres.GroupBy(c => c.Cajero).Select(g =>
        {
            var suma = g.Sum(c => c.Diferencia);
            var signo = suma < 0 ? "-" : suma > 0 ? "+" : "";
            return $"{g.Key} {signo}{Pesos(Math.Abs(suma))} en {g.Count()} cierre{(g.Count() == 1 ? "" : "s")}";
        })) + ".");
    }

    // ───────────────────────────── Exportar ─────────────────────────────

    /// <summary>Guarda el reporte en un libro de Excel, una hoja por parte. Con soloIva, solo lo del contador.</summary>
    private void Exportar(bool soloIva)
    {
        if (_reporte is not { } r)
        {
            MostrarError("Primero genere un reporte (Enter).");
            return;
        }

        var rango = r.Desde == r.Hasta ? $"{r.Desde:yyyy-MM-dd}" : $"{r.Desde:yyyy-MM-dd} a {r.Hasta:yyyy-MM-dd}";
        var dialogo = new Microsoft.Win32.SaveFileDialog
        {
            Title = soloIva ? "Exportar IVA para el contador" : "Exportar reporte a Excel",
            FileName = (soloIva ? "IVA " : "Reporte ") + rango,
            DefaultExt = ".xlsx",
            Filter = "Libro de Excel (*.xlsx)|*.xlsx",
        };
        if (dialogo.ShowDialog(Window.GetWindow(this)) != true)
            return;

        try
        {
            using var libro = new XLWorkbook();
            if (!soloIva)
            {
                var conIva = AjustesPrograma.CobraIva;
                Hoja(libro, "Resumen", ["Dato", "Valor"], new List<object[]>
                {
                    new object[] { "Desde", r.Desde.ToString("dd/MM/yyyy", Colombia) }, new object[] { "Hasta", r.Hasta.ToString("dd/MM/yyyy", Colombia) },
                    new object[] { "Total vendido", r.TotalVentas }, new object[] { "Ventas", r.CantidadVentas }, new object[] { "Ticket promedio", r.TicketPromedio },
                    new object[] { conIva ? "Ganancia (sin IVA)" : "Ganancia", r.Ganancia },
                    new object[] { conIva ? "Margen % (sobre ventas sin IVA)" : "Margen %", r.MargenPorcentaje },
                    new object[] { "Costo de lo vendido", r.CostoTotal },
                }
                .Concat(conIva ? new[] { new object[] { "Subtotal sin IVA", r.Subtotal }, new object[] { "IVA", r.TotalIva } } : [])
                .Concat(
                [
                    new object[] { "Descuentos", r.TotalDescuentos }, new object[] { "Ventas con descuento", r.VentasConDescuento },
                    new object[] { "Anuladas", r.CantidadAnuladas }, new object[] { "Total anulado", r.TotalAnulado },
                ]));
                Hoja(libro, "Por hora", ["Hora", "Ventas", "Total"],
                    (r.PorHora ?? []).Select(h => new object[] { $"{h.Hora}:00", h.CantidadVentas, h.Total }));
                Hoja(libro, "Productos", ["Puesto", "Código", "Producto", "Cantidad", "Vendido", "Ganancia", "Margen %"],
                    r.Productos.Select((p, i) => new object[] { i + 1, p.CodigoBarras, p.Nombre, p.Cantidad, p.Total, p.Ganancia, Math.Round(Margen(p), 1) }));
                Hoja(libro, "Categorías", ["Categoría", "Productos", "Unidades", "Vendido", "Ganancia", "Margen %"],
                    (r.PorCategoria ?? []).Select(c => new object[] { c.Nombre, c.Productos, c.Cantidad, c.Total, c.Ganancia, c.MargenPorcentaje }));
                Hoja(libro, "Medios de pago", ["Medio", "Ventas", "Total"],
                    r.PorMetodoPago.Select(m => new object[] { m.MetodoPago.Nombre(), m.CantidadVentas, m.Total }));
                Hoja(libro, "Cajeros", ["Cajero", "Ventas", "Total", "Ticket promedio", "Anuladas"],
                    r.PorCajero.Select(c => new object[] { c.Cajero, c.CantidadVentas, c.Total, c.TicketPromedio, c.Anuladas }));
                Hoja(libro, "Cierres", ["Turno", "Caja", "Cajero", "Cerró", "Ventas", "Vendido", "Esperado", "Contado", "Diferencia", "Observaciones"],
                    _cierres.Select(c => new object[] { c.TurnoId, c.NumeroCaja, c.Cajero, c.CerradoEl.ToLocalTime().ToString("dd/MM/yyyy h:mm tt", Colombia),
                        c.CantidadVentas, c.TotalVentas, c.EfectivoEsperado, c.EfectivoContado, c.Diferencia, c.Observaciones ?? "" }));
            }
            if (AjustesPrograma.CobraIva)
                Hoja(libro, "IVA", ["Tarifa %", "Base", "IVA", "Total"],
                    r.PorIva.Select(i => new object[] { i.Porcentaje, i.Base, i.Iva, i.Total })
                        .Append(["Total", r.PorIva.Sum(i => i.Base), r.PorIva.Sum(i => i.Iva), r.PorIva.Sum(i => i.Total)]));
            Hoja(libro, "Por día", ["Día", "Ventas", "Total", "Ganancia"],
                r.PorDia.Select(d => new object[] { d.Dia.ToString("dd/MM/yyyy", Colombia), d.CantidadVentas, d.Total, d.Ganancia }));

            libro.SaveAs(dialogo.FileName);
            MostrarInfo("Reporte exportado: " + dialogo.FileName);
            if (MessageBox.Show(Window.GetWindow(this)!, "¿Abrir el archivo ahora?", "Exportar", MessageBoxButton.YesNo, MessageBoxImage.Question)
                == MessageBoxResult.Yes)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dialogo.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MostrarError("No se pudo guardar el archivo: " + ex.Message + " (¿Lo tiene abierto en Excel?)");
        }
    }

    private static void Hoja(XLWorkbook libro, string nombre, string[] titulos, IEnumerable<object[]> filas)
    {
        var hoja = libro.Worksheets.Add(nombre);
        for (var c = 0; c < titulos.Length; c++)
            hoja.Cell(1, c + 1).Value = titulos[c];
        hoja.Row(1).Style.Font.Bold = true;
        var f = 2;
        foreach (var fila in filas)
        {
            for (var c = 0; c < fila.Length; c++)
                hoja.Cell(f, c + 1).Value = fila[c] switch
                {
                    decimal d => (XLCellValue)d,
                    int i => (XLCellValue)i,
                    long l => (XLCellValue)l,
                    _ => (XLCellValue)(fila[c]?.ToString() ?? ""),
                };
            f++;
        }
        hoja.Columns().AdjustToContents();
    }

    // ───────────────────────────── Piezas de dibujo ─────────────────────────────

    private const HorizontalAlignment Derecha = HorizontalAlignment.Right;

    private static GridLength Estrella(double peso) => new(peso, GridUnitType.Star);

    private sealed record Columna(string Titulo, GridLength Ancho, HorizontalAlignment Alineacion = HorizontalAlignment.Left, string? Orden = null);

    /// <summary>
    /// Arma una tabla con encabezado, filas con línea abajo y, si se pide, una fila de total al pie.
    /// Si hay alOrdenar, los encabezados con Orden se pueden tocar para ordenar.
    /// </summary>
    private FrameworkElement Tabla(IReadOnlyList<Columna> columnas, IReadOnlyList<IReadOnlyList<UIElement>> filas,
        IReadOnlyList<UIElement>? total = null, Func<int, Brush?>? fondoFila = null, string? ordenActual = null,
        Action<string>? alOrdenar = null, string vacio = "Sin datos.", double alto = 46, double margen = 18)
    {
        Grid Fila(IReadOnlyList<UIElement> celdas, double altura)
        {
            var grid = new Grid { Height = altura, Margin = new Thickness(margen, 0, margen, 0) };
            for (var c = 0; c < columnas.Count; c++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = columnas[c].Ancho });
                if (c >= celdas.Count)
                    continue;
                var celda = celdas[c];
                if (celda is FrameworkElement fe)
                {
                    fe.VerticalAlignment = VerticalAlignment.Center;
                    if (fe is not Panel || fe.HorizontalAlignment == HorizontalAlignment.Stretch)
                        fe.HorizontalAlignment = columnas[c].Alineacion;
                    fe.Margin = new Thickness(c == 0 ? 0 : 8, 0, 0, 0);
                }
                Grid.SetColumn(celda, c);
                grid.Children.Add(celda);
            }
            return grid;
        }

        var raiz = new DockPanel();

        // Encabezado
        var encabezado = Fila(columnas.Select(c =>
        {
            var titulo = new TextBlock
            {
                Text = c.Titulo + (c.Orden is not null && c.Orden == ordenActual ? " ↓" : ""),
                Style = (Style)FindResource("EncabezadoColumna"),
                Foreground = (Brush)FindResource(c.Orden is not null && c.Orden == ordenActual ? "Texto" : "TextoSuave"),
            };
            if (alOrdenar is not null && c.Orden is { } orden)
            {
                titulo.Cursor = Cursors.Hand;
                titulo.ToolTip = "Ordenar por esta columna";
                titulo.MouseLeftButtonUp += (_, _) => alOrdenar(orden);
            }
            return (UIElement)titulo;
        }).ToList(), 40);
        var bordeEncabezado = new Border { BorderBrush = (Brush)FindResource("Borde"), BorderThickness = new Thickness(0, 0, 0, 1), Child = encabezado };
        DockPanel.SetDock(bordeEncabezado, Dock.Top);
        raiz.Children.Add(bordeEncabezado);

        // Total
        if (total is not null && filas.Count > 0)
        {
            var pie = new Border
            {
                Background = (Brush)FindResource("Chip"), CornerRadius = new CornerRadius(0, 0, 13, 13),
                Child = Fila(total, alto + 2),
            };
            DockPanel.SetDock(pie, Dock.Bottom);
            raiz.Children.Add(pie);
        }

        if (filas.Count == 0)
        {
            raiz.Children.Add(new TextBlock
            {
                Text = vacio, Style = (Style)FindResource("TextoEtiqueta"), FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20),
            });
            return raiz;
        }

        var cuerpo = new StackPanel();
        for (var i = 0; i < filas.Count; i++)
        {
            cuerpo.Children.Add(new Border
            {
                BorderBrush = (Brush)FindResource("Borde"), BorderThickness = new Thickness(0, 0, 0, 1),
                Background = fondoFila?.Invoke(i) ?? Brushes.Transparent,
                Child = Fila(filas[i], alto),
            });
        }
        raiz.Children.Add(new ScrollViewer { Content = cuerpo, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        return raiz;
    }

    /// <summary>Gráfico de barras verticales; la resaltada va en naranja fuerte.</summary>
    private FrameworkElement Barras(IReadOnlyList<(string Etiqueta, decimal Valor)> datos, int resaltada, bool conValores)
    {
        var grid = new Grid();
        if (datos.Count == 0)
            return grid;
        var maximo = Math.Max(datos.Max(d => d.Valor), 0.0001m);
        var suave = new SolidColorBrush(Color.FromRgb(0xF6, 0xC9, 0xA9));
        var fuerte = new SolidColorBrush(Color.FromRgb(0xF2, 0xA0, 0x6E));

        for (var i = 0; i < datos.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var columna = new Grid { Margin = new Thickness(datos.Count > 20 ? 1 : 4, 0, datos.Count > 20 ? 1 : 4, 0) };
            columna.RowDefinitions.Add(new RowDefinition { Height = new GridLength((double)(maximo - datos[i].Valor), GridUnitType.Star) });
            columna.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            columna.RowDefinitions.Add(new RowDefinition { Height = new GridLength((double)datos[i].Valor, GridUnitType.Star) });
            columna.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            if (conValores && datos[i].Valor > 0)
            {
                var valor = new TextBlock
                {
                    Text = PesosCortos(datos[i].Valor), FontSize = 12, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4),
                };
                Grid.SetRow(valor, 1);
                columna.Children.Add(valor);
            }
            var barra = new Border
            {
                Background = i == resaltada ? fuerte : suave, CornerRadius = new CornerRadius(4, 4, 0, 0),
                ToolTip = $"{datos[i].Etiqueta}: {datos[i].Valor:N0}", MinHeight = datos[i].Valor > 0 ? 2 : 0,
            };
            Grid.SetRow(barra, 2);
            columna.Children.Add(barra);
            var etiqueta = new TextBlock
            {
                Text = datos[i].Etiqueta, FontSize = 12, Foreground = (Brush)FindResource("TextoSuave"),
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0),
            };
            Grid.SetRow(etiqueta, 3);
            columna.Children.Add(etiqueta);

            Grid.SetColumn(columna, i);
            grid.Children.Add(columna);
        }
        return grid;
    }

    /// <summary>Barra horizontal partida en pedazos proporcionales (con texto adentro si se da).</summary>
    private static FrameworkElement BarraApilada(IReadOnlyList<(decimal Valor, Brush Color, string? Texto)> partes, double alto)
    {
        var grid = new Grid { Height = alto };
        var visibles = partes.Where(p => p.Valor > 0).ToList();
        for (var i = 0; i < visibles.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((double)visibles[i].Valor, GridUnitType.Star) });
            var radio = alto / 2 > 10 ? 10 : alto / 2;
            var pedazo = new Border
            {
                Background = visibles[i].Color,
                CornerRadius = new CornerRadius(i == 0 ? radio : 0, i == visibles.Count - 1 ? radio : 0, i == visibles.Count - 1 ? radio : 0, i == 0 ? radio : 0),
            };
            if (visibles[i].Texto is { } texto)
                pedazo.Child = new TextBlock
                {
                    Text = texto, FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = i == 0 ? Brushes.White : Brushes.Black,
                };
            Grid.SetColumn(pedazo, i);
            grid.Children.Add(pedazo);
        }
        return grid;
    }

    private TextBlock Texto(string texto, bool negrita = false, bool suave = false, bool mono = false, double tamano = 15, string? color = null)
    {
        var t = new TextBlock
        {
            Text = texto, FontSize = tamano, TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = negrita ? FontWeights.Bold : FontWeights.Normal,
            Foreground = (Brush)FindResource(color ?? (suave ? "TextoSuave" : "Texto")),
        };
        if (mono)
            t.FontFamily = (FontFamily)FindResource("Recibo");
        return t;
    }

    private Border Pastilla(string texto, string fondo, string color) => new()
    {
        Style = (Style)FindResource("Pastilla"),
        Background = (Brush)FindResource(fondo),
        Child = new TextBlock { Text = texto, Style = (Style)FindResource("TextoPastilla"), Foreground = (Brush)FindResource(color) },
    };

    private static string Pesos(decimal valor) => valor.ToString("C0", Colombia);

    /// <summary>$ 7,04 M o $ 812 mil, para gráficos.</summary>
    private static string PesosCortos(decimal valor) => valor switch
    {
        >= 1_000_000 => $"$ {valor / 1_000_000:0.##} M",
        >= 1_000 => $"$ {valor / 1_000:0} mil",
        _ => Pesos(valor),
    };

    private void MostrarInfo(string mensaje)
    {
        BordeMensaje.Background = (Brush)FindResource("AcentoMuySuave");
        TextoMensaje.Foreground = (Brush)FindResource("AcentoTexto");
        TextoMensaje.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        SystemSounds.Beep.Play();
        BordeMensaje.Background = (Brush)FindResource("RojoSuave");
        TextoMensaje.Foreground = (Brush)FindResource("Rojo");
        TextoMensaje.Text = mensaje;
    }
}
