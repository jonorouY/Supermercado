namespace Supermercado.Escritorio.Paginas;

/// <summary>Vincula las consultas con la vida de una página, antes de cerrar su autorización temporal.</summary>
internal sealed class ConsultasPagina
{
    private readonly CancellationTokenSource _fin = new();

    public ConsultasPagina() => Token = _fin.Token;

    public CancellationToken Token { get; }

    public bool Canceladas => Token.IsCancellationRequested;

    public void Cancelar()
    {
        if (Canceladas)
            return;

        _fin.Cancel();
        _fin.Dispose();
    }
}
