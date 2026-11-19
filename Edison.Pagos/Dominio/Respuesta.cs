namespace Edison.Pagos.Dominio;

// Por qué falló una operación. Los controladores lo traducen a un código HTTP.
public enum TipoError
{
    Ninguno,
    NoEncontrado, // 404: el recurso no existe o no es del usuario
    Conflicto     // 409: existe, pero su estado no permite la operación
}

// Resultado de una operación del servicio: el valor, o el motivo por el que no se pudo hacer.
// Es la misma idea que Resultado<T> del servidor principal, con el tipo de error agregado para
// poder elegir el código HTTP.
public sealed class Respuesta<T>
{
    public T? Valor { get; }
    public TipoError Error { get; }
    public string Mensaje { get; }

    public bool Ok => Error == TipoError.Ninguno;

    private Respuesta(T? valor, TipoError error, string mensaje)
    {
        Valor = valor;
        Error = error;
        Mensaje = mensaje;
    }

    public static Respuesta<T> Exito(T valor)
    {
        return new Respuesta<T>(valor, TipoError.Ninguno, string.Empty);
    }

    public static Respuesta<T> Fallo(TipoError error, string mensaje)
    {
        return new Respuesta<T>(default, error, mensaje);
    }
}
