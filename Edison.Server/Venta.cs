namespace Edison.Server;

// Venta de un vehículo: una reserva Confirmada cuyo pago fue acreditado (SP1, SP3). Guarda copia
// del usuario, el modelo y el importe para que el registro no dependa de datos que pueden cambiar.
public sealed class Venta
{
    public int Id { get; init; }
    public int IdReserva { get; init; }
    public int IdPago { get; init; }
    public string NombreUsuario { get; init; } = string.Empty;
    public int IdModeloVehiculo { get; init; }
    public string NombreModelo { get; init; } = string.Empty;
    public decimal Importe { get; init; }
    public DateTime FechaPagoUtc { get; init; }
    public DateTime FechaRegistroUtc { get; init; }
}

public enum EstadoRegistroVenta
{
    Creada,             // la notificación generó una venta nueva
    YaRegistrada,       // la misma notificación ya había llegado: se devuelve la venta existente
    ReservaInexistente, // no hay una reserva con ese id
    Rechazada           // la reserva existe pero no se puede vender (ver Mensaje)
}

// Resultado de procesar una notificación de pago. Venta viene cargada en Creada y YaRegistrada.
public sealed class ResultadoVenta
{
    public EstadoRegistroVenta Estado { get; }
    public Venta? Venta { get; }
    public string Mensaje { get; }

    private ResultadoVenta(EstadoRegistroVenta estado, Venta? venta, string mensaje)
    {
        Estado = estado;
        Venta = venta;
        Mensaje = mensaje;
    }

    public static ResultadoVenta Creada(Venta venta)
    {
        return new ResultadoVenta(EstadoRegistroVenta.Creada, venta, string.Empty);
    }

    public static ResultadoVenta YaRegistrada(Venta venta)
    {
        return new ResultadoVenta(EstadoRegistroVenta.YaRegistrada, venta, string.Empty);
    }

    public static ResultadoVenta ReservaInexistente()
    {
        return new ResultadoVenta(
            EstadoRegistroVenta.ReservaInexistente, null, "La reserva no existe.");
    }

    public static ResultadoVenta Rechazada(string mensaje)
    {
        return new ResultadoVenta(EstadoRegistroVenta.Rechazada, null, mensaje);
    }
}
