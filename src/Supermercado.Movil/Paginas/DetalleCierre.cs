using Microsoft.Maui.Controls.Shapes;
using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Ventas;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil.Paginas;

internal sealed class PaginaDetalleCierre : ContentPage
{
    private readonly CierreResumenDto _resumen;
    private readonly VerticalStackLayout _contenido = new() { Padding = 14, Spacing = 11 };
    private CancellationTokenSource? _carga;
    private bool _cargado;

    public PaginaDetalleCierre(CierreResumenDto resumen)
    {
        _resumen = resumen;
        Title = "Cierre de caja";
        BackgroundColor = Ui.Fondo;
        Content = new ScrollView { Content = _contenido };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!_cargado)
            await CargarAsync();
    }

    protected override void OnDisappearing()
    {
        _carga?.Cancel();
        base.OnDisappearing();
    }

    private async Task CargarAsync()
    {
        _carga?.Cancel();
        using var carga = new CancellationTokenSource();
        _carga = carga;
        _contenido.Clear();
        _contenido.Add(Resumen());
        _contenido.Add(Persona());
        var zona = new VerticalStackLayout { Spacing = 11 };
        _contenido.Add(zona);
        zona.Add(new ActivityIndicator { IsRunning = true, Color = Ui.AcentoFuerte });
        try
        {
            var turno = await App.Api.DetalleCierreAsync(_resumen.TurnoId, carga.Token);
            carga.Token.ThrowIfCancellationRequested();
            zona.Clear();
            var movimientos = new ContentView();
            zona.Add(Efectivo(turno, movimientos));
            zona.Add(Ventas(turno));
            if (!string.IsNullOrWhiteSpace(turno.Observaciones))
                zona.Add(Tarjeta("Observación", Ui.Etiqueta(turno.Observaciones, 15)));
            var compartir = Ui.Pastilla("Compartir");
            Ui.Marcar(compartir, false);
            compartir.MinimumHeightRequest = 44;
            compartir.Clicked += async (_, _) => await CompartirAsync(turno);
            var verVentas = Ui.Pastilla(turno.CantidadVentas == 1 ? "Ver la venta" : $"Ver las {turno.CantidadVentas} ventas");
            Ui.Marcar(verVentas, false);
            verVentas.MinimumHeightRequest = 44;
            var lista = new VerticalStackLayout { Spacing = 8, IsVisible = false };
            verVentas.Clicked += async (_, _) => await MostrarVentasAsync(turno.Id, lista, verVentas);
            zona.Add(turno.CantidadVentas > 0 ? Columnas(compartir, verVentas) : compartir);
            zona.Add(lista);
            if (turno.TotalIngresos != 0 || turno.TotalRetiros != 0 || turno.TotalGastos != 0)
                await CargarMovimientosAsync(turno.Id, movimientos, carga.Token);
            _cargado = !carga.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (carga.IsCancellationRequested) { }
        catch (ErrorApiException ex)
        {
            if (!carga.IsCancellationRequested && !await Ui.SesionVencidaAsync(this, ex))
            {
                zona.Clear();
                zona.Add(Ui.Error(ex.Message, CargarAsync));
            }
        }
        finally
        {
            if (_carga == carga)
                _carga = null;
        }
    }

    private View Resumen()
    {
        var diferencia = _resumen.Diferencia;
        var (fondo, color) = diferencia switch
        {
            < 0 => (EstiloReporte.RojoClaro, EstiloReporte.RojoTexto),
            > 0 => (EstiloReporte.AmarilloClaro, EstiloReporte.AmarilloTexto),
            _ => (EstiloReporte.VerdeClaro, EstiloReporte.VerdeTexto),
        };
        var estado = new VerticalStackLayout
        {
            Children = { Ui.Etiqueta(Resultado(diferencia).ToUpperInvariant(), 15, true, color),
                EstiloReporte.Monto(Math.Abs(diferencia), 32, color, 155) },
        };
        var montos = new VerticalStackLayout { Spacing = 2, HorizontalOptions = LayoutOptions.End };
        foreach (var (texto, monto) in new[] { ("Debía haber", _resumen.EfectivoEsperado), ("Contado", _resumen.EfectivoContado) })
        {
            var etiqueta = Ui.Etiqueta(texto, 12, color: Ui.TextoSuave);
            etiqueta.HorizontalTextAlignment = TextAlignment.End;
            var valor = EstiloReporte.Monto(monto, 15, ancho: 102);
            valor.HorizontalTextAlignment = TextAlignment.End;
            montos.Add(etiqueta);
            montos.Add(valor);
        }
        var tarjeta = Ui.Tarjeta(Columnas(estado, montos), 14);
        tarjeta.BackgroundColor = fondo;
        return tarjeta;
    }

    private View Persona()
    {
        var inicio = _resumen.AbiertoEl.ToLocalTime();
        var fin = _resumen.CerradoEl.ToLocalTime();
        var termina = inicio.Date == fin.Date ? "" : $"{fin:ddd d MMM} ";
        var duracion = _resumen.CerradoEl - _resumen.AbiertoEl;
        var tiempo = duracion.TotalHours >= 1 ? $"{(int)duracion.TotalHours} h {duracion.Minutes} min" : $"{duracion.Minutes} min";
        var datos = new VerticalStackLayout
        {
            Spacing = 2,
            Children = { Ui.Etiqueta($"{_resumen.Cajero} · Caja {_resumen.NumeroCaja}", 15, true),
                Ui.Etiqueta($"{inicio:ddd d MMM} · {EstiloReporte.Hora(inicio)} – {termina}{EstiloReporte.Hora(fin)} · {tiempo}",
                    12, color: Ui.TextoSuave) },
        };
        if (_resumen.CerradoPor is { } cerrador && !string.Equals(cerrador, _resumen.Cajero, StringComparison.Ordinal))
            datos.Add(Ui.Etiqueta($"Cerró {cerrador}", 12, color: Ui.TextoSuave));
        return Ui.Tarjeta(Columnas(EstiloReporte.Persona(_resumen.Cajero, Ui.AcentoSuave), datos, GridLength.Auto), 13);
    }

    private View Efectivo(TurnoDto turno, View movimientos)
    {
        var efectivo = turno.PorMetodoPago.FirstOrDefault(m => m.MetodoPago == MetodoPago.Efectivo);
        var valores = new VerticalStackLayout { Spacing = 7 };
        valores.Add(Fila("Base inicial", Ui.Pesos(turno.BaseInicial)));
        valores.Add(Fila($"+ Ventas en efectivo ({efectivo?.CantidadVentas ?? 0})", Ui.Pesos(efectivo?.Total ?? 0)));
        if (turno.AbonosEfectivo != 0)
            valores.Add(Fila("+ Abonos en efectivo", Ui.Pesos(turno.AbonosEfectivo)));
        if (turno.TotalIngresos != 0)
            valores.Add(Fila("+ Ingresos de caja", Ui.Pesos(turno.TotalIngresos)));
        if (turno.TotalRetiros + turno.TotalGastos != 0)
            valores.Add(Fila("− Retiros y gastos", EstiloReporte.Diferencia(-turno.TotalRetiros - turno.TotalGastos), EstiloReporte.RojoTexto));
        valores.Add(movimientos);
        valores.Add(EstiloReporte.Separador());
        valores.Add(Fila("Debía haber", Ui.Pesos(_resumen.EfectivoEsperado), negrita: true));
        valores.Add(Fila("Contado", Ui.Pesos(_resumen.EfectivoContado), negrita: true));
        valores.Add(EstiloReporte.Separador());
        var color = _resumen.Diferencia < 0 ? EstiloReporte.RojoTexto :
            _resumen.Diferencia > 0 ? EstiloReporte.AmarilloTexto : EstiloReporte.VerdeTexto;
        valores.Add(Fila(Resultado(_resumen.Diferencia), EstiloReporte.Diferencia(_resumen.Diferencia), color, true));
        return Tarjeta("Efectivo en la caja", valores);
    }

    private async Task CargarMovimientosAsync(long turnoId, ContentView contenedor, CancellationToken ct)
    {
        try
        {
            var movimientos = await App.Api.MovimientosCierreAsync(turnoId, ct);
            ct.ThrowIfCancellationRequested();
            var filas = new VerticalStackLayout { Spacing = 3 };
            foreach (var m in movimientos)
                filas.Add(Fila($"{m.Tipo.Nombre()} · {m.Concepto}", EstiloReporte.Diferencia(m.Tipo.Signo() * m.Valor),
                    Ui.TextoSuave, tamano: 12));
            contenedor.Content = filas;
        }
        catch (ErrorApiException ex)
        {
            if (!ct.IsCancellationRequested && !await Ui.SesionVencidaAsync(this, ex))
                contenedor.Content = Ui.Error("No se pudieron cargar los conceptos de caja.",
                    () => CargarMovimientosAsync(turnoId, contenedor, CancellationToken.None));
        }
    }

    private static View Ventas(TurnoDto turno)
    {
        var medios = turno.PorMetodoPago.OrderByDescending(m => m.Total).ToArray();
        var filas = new VerticalStackLayout { Spacing = 7 };
        filas.Add(Fila(EstiloReporte.Cantidad(turno.CantidadVentas, "venta", "ventas"), Ui.Pesos(turno.TotalVentas), negrita: true));
        var barra = new Grid { HeightRequest = 10, ColumnSpacing = 2 };
        foreach (var m in medios.Where(m => m.Total > 0))
        {
            var i = barra.ColumnDefinitions.Count;
            barra.ColumnDefinitions.Add(new ColumnDefinition(new GridLength((double)m.Total, GridUnitType.Star)));
            barra.Add(new BoxView { Color = PaginaResumen.ColorPago(m.MetodoPago) }, i);
        }
        if (barra.ColumnDefinitions.Count > 0)
            filas.Add(barra);
        foreach (var m in medios)
        {
            var punto = new Border
            {
                WidthRequest = 10, HeightRequest = 10, VerticalOptions = LayoutOptions.Center,
                StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 3 },
                BackgroundColor = PaginaResumen.ColorPago(m.MetodoPago),
            };
            filas.Add(Columnas(punto, Fila($"{m.MetodoPago.Nombre()} · {m.CantidadVentas}", Ui.Pesos(m.Total)), GridLength.Auto));
        }
        return Tarjeta("Ventas del turno", filas);
    }

    private async Task MostrarVentasAsync(long id, VerticalStackLayout lista, Button boton)
    {
        lista.IsVisible = !lista.IsVisible;
        if (!lista.IsVisible || lista.Children.Count > 0)
            return;
        boton.IsEnabled = false;
        try
        {
            var ventas = await App.Api.VentasDelTurnoAsync(id, CancellationToken.None);
            lista.Add(Ui.Etiqueta("Ventas del turno", 17, true));
            foreach (var venta in ventas)
                lista.Add(Ui.Tarjeta(Fila($"#{venta.Id} · {EstiloReporte.Hora(venta.FechaHora)}\n{venta.MetodoPago.Nombre()}" +
                    (venta.Anulada ? " · Anulada" : ""), Ui.Pesos(venta.Total)), 10));
            if (ventas.Count == 0)
                lista.Add(Ui.Etiqueta("No hay ventas registradas en este turno.", 14, color: Ui.TextoSuave));
            await ((ScrollView)Content).ScrollToAsync(lista, ScrollToPosition.Start, true);
        }
        catch (ErrorApiException ex)
        {
            if (!await Ui.SesionVencidaAsync(this, ex))
                lista.Add(Ui.Error(ex.Message, async () =>
                {
                    lista.Clear();
                    lista.IsVisible = false;
                    await MostrarVentasAsync(id, lista, boton);
                }));
        }
        finally { boton.IsEnabled = true; }
    }

    private async Task CompartirAsync(TurnoDto turno)
    {
        var texto = $"Cierre de caja {turno.NumeroCaja} · {turno.Cajero}\n{_resumen.CerradoEl.ToLocalTime():g}\n" +
            $"Vendido {Ui.Pesos(turno.TotalVentas)} · {EstiloReporte.Cantidad(turno.CantidadVentas, "venta", "ventas")}\n" +
            $"Debía haber {Ui.Pesos(_resumen.EfectivoEsperado)}\nContado {Ui.Pesos(_resumen.EfectivoContado)}\n" +
            $"{Resultado(_resumen.Diferencia)} {EstiloReporte.Diferencia(_resumen.Diferencia)}";
        await Share.Default.RequestAsync(new ShareTextRequest(texto, "Compartir cierre de caja"));
    }

    private static Border Tarjeta(string titulo, View cuerpo) =>
        Ui.Tarjeta(new VerticalStackLayout { Spacing = 9, Children =
            { Ui.Etiqueta(titulo.ToUpperInvariant(), 13, true, Ui.AcentoFuerte), cuerpo } }, 14);

    private static Grid Fila(string nombre, string monto, Color? color = null, bool negrita = false, double tamano = 14)
    {
        var valor = Ui.Etiqueta(monto, tamano, true, color);
        valor.HorizontalTextAlignment = TextAlignment.End;
        return Columnas(Ui.Etiqueta(nombre, tamano, negrita, color), valor, GridLength.Star, GridLength.Auto);
    }

    private static Grid Columnas(View izquierda, View derecha, GridLength? primera = null, GridLength? segunda = null)
    {
        var fila = new Grid { ColumnSpacing = 8, ColumnDefinitions =
            { new ColumnDefinition(primera ?? GridLength.Star), new ColumnDefinition(segunda ?? GridLength.Star) } };
        fila.Add(izquierda, 0);
        fila.Add(derecha, 1);
        return fila;
    }

    private static string Resultado(decimal diferencia) => diferencia < 0 ? "Faltaron" : diferencia > 0 ? "Sobraron" : "Cuadró";
}
