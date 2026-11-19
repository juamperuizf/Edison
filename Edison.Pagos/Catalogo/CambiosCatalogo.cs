namespace Edison.Pagos.Catalogo;

internal sealed class CambiosCatalogo
{
    private readonly object _lock = new();
    private TaskCompletionSource _proximo = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task EsperarAviso()
    {
        lock (_lock)
        {
            return _proximo.Task;
        }
    }

    public void Avisar()
    {
        lock (_lock)
        {
            TaskCompletionSource anterior = _proximo;
            _proximo = new(TaskCreationOptions.RunContinuationsAsynchronously);
            anterior.SetResult();
        }
    }
}
