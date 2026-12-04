using System.Globalization;
using System.Net;
using Microsoft.Maui.Controls.Shapes;
using Supermercado.Movil.Servicios;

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
    private readonly BarraMovil _barra;
    private readonly IReadOnlyList<Periodo> _periodos;
    private Periodo _periodo;
    private CancellationTokenSource? _carga;

    /// <summary>Donde cada reporte pone lo suyo.</summary>
    protected VerticalStackLayout Contenido { get; } = new() { Spacing = 10 };

    private protected PaginaReporte(string titulo, IReadOnlyList<Periodo> periodos)
    {
        Title = titulo;
        BackgroundColor = Ui.Fondo;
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
        var raiz = new Grid();
        _barra = new BarraMovil(this, raiz, _refrescar, () => CargarAsync());
        Content = raiz;
    }

    private bool _cargadoUnaVez;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        BarraMovil.AjustarBarraDeEstado(true);
        // Al volver a la pestaña se actualiza solo (las ventas de hoy cambian a cada rato).
        await CargarAsync(mostrarCargando: !_cargadoUnaVez);
        _cargadoUnaVez = true;
    }

    protected override void OnDisappearing()
    {
        _carga?.Cancel();
        _barra.CerrarMenu();
        BarraMovil.AjustarBarraDeEstado(false);
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() => _barra.CerrarMenu() || base.OnBackButtonPressed();

    private async Task CargarAsync(bool mostrarCargando = true)
    {
        _carga?.Cancel();
        using var carga = new CancellationTokenSource();
        _carga = carga;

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
            _barra.Actualizado();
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
            _barra.RegistrarError(ex);
            Contenido.Clear();
            Contenido.Add(Ui.Error(ex.Message, () => CargarAsync()));
        }
        finally
        {
            if (_carga == carga)
            {
                _carga = null;
                _refrescar.IsRefreshing = false;
            }
        }
    }

    /// <summary>Pide los datos al servidor y arma lo que se muestra.</summary>
    protected abstract Task<IReadOnlyList<View>> ConstruirAsync(DateOnly desde, DateOnly hasta, CancellationToken ct);

    private protected static async Task<T?> CargarDatoOpcionalAsync<T>(Func<Task<T?>> cargar) where T : class
    {
        try
        {
            return await cargar();
        }
        catch (ErrorApiException ex) when (ex.Estado != HttpStatusCode.Unauthorized)
        {
            return null;
        }
    }

    protected static View Vacio(string mensaje) =>
        Ui.Tarjeta(Ui.Etiqueta(mensaje, 15, color: Ui.TextoSuave), 20).Margen(0, 12, 0, 0);
}

internal static class EstiloReporte
{
    public static readonly Color TextoSobreOscuro = Color.FromArgb("#BFB6B0");
    public static readonly Color VerdeSobreOscuro = Color.FromArgb("#55D989");
    public static readonly Color RojoSobreOscuro = Color.FromArgb("#FFA5AA");
    public static readonly Color VerdeClaro = Color.FromArgb("#DDF6E7");
    public static readonly Color VerdeTexto = Color.FromArgb("#17643E");
    public static readonly Color AmarilloClaro = Color.FromArgb("#FFF0CB");
    public static readonly Color AmarilloTexto = Color.FromArgb("#873C11");
    public static readonly Color RojoClaro = Color.FromArgb("#FDE5E6");
    public static readonly Color RojoTexto = Color.FromArgb("#A52127");

    public static Border Resumen(View contenido) => new()
    {
        BackgroundColor = Ui.Oscuro,
        StrokeThickness = 0,
        StrokeShape = new RoundRectangle { CornerRadius = 22 },
        Padding = 16,
        Content = contenido,
    };

    public static Label Monto(decimal valor, double tamano, Color? color = null, double? ancho = null)
    {
        var texto = Ui.Pesos(valor);
        if (ancho is { } disponible)
            tamano = Math.Min(tamano, Math.Max(10, disponible / (texto.Length * 0.57)));
        return Ui.Etiqueta(texto, tamano, negrita: true, color: color);
    }

    public static View Separador(Color? color = null) => new BoxView
    {
        HeightRequest = 1,
        Color = color ?? Ui.Borde,
        Margin = new Thickness(0, 3),
    };

    public static string Cantidad(int n, string uno, string varios) => n == 1 ? $"1 {uno}" : $"{n:N0} {varios}";

    public static string Hora(DateTimeOffset hora) => hora.ToLocalTime().ToString("h:mm tt", CultureInfo.CurrentCulture);

    public static string Iniciales(string nombre) =>
        string.Concat(nombre.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => char.ToUpperInvariant(p[0])));

    public static Border Persona(string nombre, Color fondo)
    {
        var siglas = Ui.Etiqueta(Iniciales(nombre), 12, negrita: true);
        siglas.HorizontalTextAlignment = TextAlignment.Center;
        siglas.VerticalTextAlignment = TextAlignment.Center;
        return new Border
        {
            WidthRequest = 34,
            HeightRequest = 34,
            VerticalOptions = LayoutOptions.Start,
            BackgroundColor = fondo,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 17 },
            Content = siglas,
        };
    }

    public static string Diferencia(decimal monto) => (monto > 0 ? "+" : monto < 0 ? "−" : "") + Ui.Pesos(Math.Abs(monto));
}
