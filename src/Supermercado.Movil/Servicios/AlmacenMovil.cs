namespace Supermercado.Movil.Servicios;

internal sealed class AlmacenMovil : IAlmacenMovil
{
    private const string ClaveServidor = "servidor";
    private const string ClaveSesion = "sesion";

    public string LeerServidor() => Preferences.Default.Get(ClaveServidor, "");
    public void GuardarServidor(string servidor) => Preferences.Default.Set(ClaveServidor, servidor);
    public void BorrarServidor() => Preferences.Default.Remove(ClaveServidor);
    public Task<string?> LeerSesionAsync() => SecureStorage.Default.GetAsync(ClaveSesion);
    public Task GuardarSesionAsync(string sesion) => SecureStorage.Default.SetAsync(ClaveSesion, sesion);
    public void BorrarSesion() => SecureStorage.Default.Remove(ClaveSesion);
}
