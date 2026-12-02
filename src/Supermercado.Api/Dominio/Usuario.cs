using Supermercado.Contratos.Usuarios;

namespace Supermercado.Api.Dominio;

/// <summary>Persona que usa el programa (cajero o administrador). Se guarda en la tabla "usuarios".</summary>
public class Usuario
{
    public int Id { get; set; }

    /// <summary>Nombre de la persona, como sale en el cierre de caja. Ej: "Ana Pérez".</summary>
    public string Nombre { get; set; } = "";

    /// <summary>Con lo que ingresa, siempre en minúsculas. Ej: "ana". No se puede repetir.</summary>
    public string NombreUsuario { get; set; } = "";

    /// <summary>La contraseña NO se guarda: se guarda una "huella" de ella que no se puede revertir.</summary>
    public string ClaveHash { get; set; } = "";

    public Rol Rol { get; set; }

    /// <summary>Tareas de administrador que se le dieron a un cajero (a un administrador no le hacen falta).</summary>
    public Permiso Permisos { get; set; }

    /// <summary>Los usuarios no se borran (quedan en las ventas y cierres): se desactivan.</summary>
    public bool Activo { get; set; } = true;

    /// <summary>True si tiene una contraseña temporal que le puso el administrador.</summary>
    public bool DebeCambiarClave { get; set; }

    /// <summary>Contraseñas equivocadas seguidas. Después de varias, el usuario se bloquea unos minutos.</summary>
    public int IntentosFallidos { get; set; }

    public DateTimeOffset? BloqueadoHasta { get; set; }

    public DateTimeOffset CreadoEl { get; set; }

    public DateTimeOffset ActualizadoEl { get; set; }
}

/// <summary>
/// Una sesión abierta (un usuario que ingresó en una caja). La caja guarda un código secreto (token)
/// y aquí se guarda solo su huella, así que ni con acceso a la base de datos se puede suplantar a nadie.
/// </summary>
public class Sesion
{
    public long Id { get; set; }

    public string TokenHash { get; set; } = "";

    public int UsuarioId { get; set; }

    public Usuario? Usuario { get; set; }

    public int? NumeroCaja { get; set; }

    public DateTimeOffset CreadaEl { get; set; }

    /// <summary>Se alarga sola mientras la caja se use. Si se deja de usar, vence.</summary>
    public DateTimeOffset ExpiraEl { get; set; }
}
