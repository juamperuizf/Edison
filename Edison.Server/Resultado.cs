namespace Edison.Server;

public sealed class Resultado<T>
{
    public bool Ok { get; }
    public T? Valor { get; }
    public string Error { get; }

    private Resultado(bool ok, T? valor, string error)
    {
        Ok = ok;
        Valor = valor;
        Error = error;
    }

    public static Resultado<T> Exito(T? valor)
    {
        return new Resultado<T>(true, valor, string.Empty);
    }

    public static Resultado<T> Fallo(string error)
    {
        return new Resultado<T>(false, default, error);
    }
}
