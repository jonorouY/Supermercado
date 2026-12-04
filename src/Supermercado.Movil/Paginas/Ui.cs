using System.Globalization;
using System.Net;
using Microsoft.Maui.Controls.Shapes;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil.Paginas;

/// <summary>Colores y piezas de pantalla de la app, con el diseño Afin de la caja.</summary>
internal static class Ui
{
    public static readonly Color Acento = Color.FromArgb("#F2A06E");
    public static readonly Color AcentoFuerte = Color.FromArgb("#E8875A");
    public static readonly Color AcentoSuave = Color.FromArgb("#FBE6D8");
    public static readonly Color Oscuro = Color.FromArgb("#1F1B18");
    public static readonly Color Fondo = Color.FromArgb("#F3EFEA");
    public static readonly Color Superficie = Colors.White;
    public static readonly Color Borde = Color.FromArgb("#E9E2DB");
    public static readonly Color Texto = Color.FromArgb("#1F1B18");
    public static readonly Color TextoSuave = Color.FromArgb("#7C746C");
    public static readonly Color Rojo = Color.FromArgb("#DC2626");
    public static readonly Color Verde = Color.FromArgb("#16A34A");

    public static string Pesos(decimal valor) => valor.ToString("C0");

    public static string Precio(decimal valor) => valor.ToString(valor == decimal.Truncate(valor) ? "C0" : "C2");

    /// <summary>Solo la primera letra en mayúscula: "jueves 3 de diciembre" → "Jueves 3 de diciembre".</summary>
    public static string Mayuscula(string texto) =>
        texto.Length == 0 ? texto : char.ToUpper(texto[0], System.Globalization.CultureInfo.CurrentCulture) + texto[1..];

    public static Label Etiqueta(string texto, double tamano = 15, bool negrita = false, Color? color = null) => new()
    {
        Text = texto,
        FontSize = tamano,
        FontFamily = negrita ? "OpenSansSemibold" : "OpenSansRegular",
        TextColor = color ?? Texto,
    };

    public static Label Titulo(string texto) => Etiqueta(texto, 18, negrita: true).Margen(0, 18, 0, 8);

    public static T Margen<T>(this T vista, double izquierda, double arriba, double derecha, double abajo) where T : View
    {
        vista.Margin = new Thickness(izquierda, arriba, derecha, abajo);
        return vista;
    }

    /// <summary>Recuadro blanco con bordes redondeados.</summary>
    public static Border Tarjeta(View contenido, double relleno = 16) => new()
    {
        Content = contenido,
        BackgroundColor = Superficie,
        Stroke = Borde,
        StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = 14 },
        Padding = relleno,
    };

    public static Entry Campo(string ayuda, bool esClave = false, Keyboard? teclado = null) => new()
    {
        Placeholder = ayuda,
        IsPassword = esClave,
        Keyboard = teclado ?? Keyboard.Default,
        FontSize = 18,
        TextColor = Texto,
        PlaceholderColor = TextoSuave,
        BackgroundColor = Superficie,
        IsSpellCheckEnabled = false,
        IsTextPredictionEnabled = false,
        HeightRequest = 54,
    };

    public static Entry CampoDecimal(string ayuda)
    {
        var campo = Campo(ayuda, teclado: Keyboard.Numeric);
        campo.HandlerChanged += (_, _) =>
        {
            if (campo.Handler?.PlatformView is Android.Widget.EditText entrada)
            {
                entrada.KeyListener = Android.Text.Method.DigitsKeyListener.GetInstance("0123456789,.");
                entrada.SetRawInputType(Android.Text.InputTypes.ClassNumber | Android.Text.InputTypes.NumberFlagDecimal);
            }
        };
        return campo;
    }

    public static bool LeerDecimal(string? texto, out decimal valor) =>
        decimal.TryParse(texto?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out valor);

    public static Button BotonPrincipal(string texto) => new()
    {
        Text = texto,
        BackgroundColor = Acento,
        TextColor = Oscuro,
        FontFamily = "OpenSansSemibold",
        FontSize = 18,
        CornerRadius = 14,
        HeightRequest = 56,
    };

    public static Button BotonTexto(string texto) => new()
    {
        Text = texto,
        BackgroundColor = Colors.Transparent,
        TextColor = AcentoFuerte,
        FontFamily = "OpenSansSemibold",
        FontSize = 15,
    };

    /// <summary>Botón tipo "pastilla" para escoger el periodo (Hoy, Ayer, 7 días...).</summary>
    public static Button Pastilla(string texto) => new()
    {
        Text = texto,
        FontSize = 14,
        FontFamily = "OpenSansSemibold",
        CornerRadius = 18,
        HeightRequest = 38,
        Padding = new Thickness(16, 0),
        BorderWidth = 1,
        BorderColor = Borde,
    };

    public static void Marcar(Button pastilla, bool activa)
    {
        pastilla.BackgroundColor = activa ? Oscuro : Superficie;
        pastilla.TextColor = activa ? Colors.White : Texto;
    }

    /// <summary>
    /// Una fila de reporte: nombre y detalle a la izquierda, valor a la derecha y, debajo, una barra que muestra
    /// cuánto pesa frente al mayor (<paramref name="proporcion"/> de 0 a 1).
    /// </summary>
    public static View Fila(string nombre, string? detalle, string valor, double proporcion, Color? colorValor = null)
    {
        var izquierda = new VerticalStackLayout { Spacing = 1 };
        izquierda.Add(new Label
        {
            Text = nombre, FontSize = 15, TextColor = Texto, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1,
        });
        if (!string.IsNullOrEmpty(detalle))
            izquierda.Add(Etiqueta(detalle, 12, color: TextoSuave));

        var arriba = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 12,
        };
        arriba.Add(izquierda, 0);
        var etiquetaValor = Etiqueta(valor, 15, negrita: true, color: colorValor);
        etiquetaValor.VerticalOptions = LayoutOptions.Center;
        arriba.Add(etiquetaValor, 1);

        proporcion = Math.Clamp(double.IsFinite(proporcion) ? proporcion : 0, 0, 1);
        var barra = new Grid
        {
            HeightRequest = 6,
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(Math.Max(proporcion, 0.001), GridUnitType.Star)),
                new ColumnDefinition(new GridLength(Math.Max(1 - proporcion, 0.001), GridUnitType.Star)),
            },
        };
        barra.Add(new Border { BackgroundColor = Acento, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 3 } }, 0);

        var fila = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(0, 8) };
        fila.Add(arriba);
        fila.Add(barra);
        return fila;
    }

    /// <summary>Un cuadro con un número grande (Vendido, Ganancia...).</summary>
    public static Border Indicador(string nombre, string valor, string? detalle = null, Color? colorValor = null)
    {
        var contenido = new VerticalStackLayout { Spacing = 2 };
        contenido.Add(Etiqueta(nombre, 13, color: TextoSuave));
        var numero = Etiqueta(valor, 22, negrita: true, color: colorValor);
        numero.LineBreakMode = LineBreakMode.NoWrap;
        contenido.Add(numero);
        if (detalle is not null)
            contenido.Add(Etiqueta(detalle, 12, color: TextoSuave));
        return Tarjeta(contenido, 14);
    }

    /// <summary>Mensaje de error dentro de la pantalla, con botón para intentar de nuevo.</summary>
    public static View Error(string mensaje, Func<Task> reintentar)
    {
        var boton = BotonTexto("Intentar de nuevo");
        boton.HorizontalOptions = LayoutOptions.Start;
        boton.Clicked += async (_, _) => await reintentar();
        var contenido = new VerticalStackLayout { Spacing = 6 };
        contenido.Add(Etiqueta(mensaje, 15, color: Rojo));
        contenido.Add(boton);
        return Tarjeta(contenido);
    }

    /// <summary>Si la sesión venció, avisa y vuelve a la pantalla de ingreso. Devuelve true si fue eso.</summary>
    public static async Task<bool> SesionVencidaAsync(Page pagina, Exception error)
    {
        if (error is not ErrorApiException { Estado: HttpStatusCode.Unauthorized })
            return false;
        await pagina.DisplayAlertAsync("Sesión vencida", "Su sesión se cerró o venció. Ingrese de nuevo.", "Aceptar");
        await App.SalirAsync();
        return true;
    }

}
