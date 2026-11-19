namespace Edison.Pagos.Dominio;

// Estados de un pago. Nace Pendiente al registrarse (SGP1) y el procesamiento (SGP2) lo deja
// Acreditado o Rechazado. Los dos últimos son finales: un pago procesado no vuelve a cambiar.
public enum EstadoPago
{
    Pendiente,
    Acreditado,
    Rechazado
}

// Solicitud de pago de una reserva confirmada. El importe se copia de la reserva al registrarlo:
// es el precio que tenía el modelo cuando se reservó, y no se aceptan pagos parciales.
public sealed class Pago
{
    public int Id { get; set; }
    public int IdReserva { get; set; }
    public string NombreUsuario { get; set; } = string.Empty;
    public int IdModelo { get; set; }
    public string NombreModelo { get; set; } = string.Empty;
    public decimal Importe { get; set; }
    public EstadoPago Estado { get; set; }
    public DateTime FechaSolicitudUtc { get; set; }
    public DateTime? FechaProcesamientoUtc { get; set; }

    // true cuando el servidor principal ya confirmó que recibió la notificación del pago (SGP4).
    public bool Notificado { get; set; }
}
