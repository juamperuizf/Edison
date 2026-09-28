namespace Edison.Network.Entities
{
    // Estados posibles de una reserva de vehículo
    public enum EstadoReserva
    {
        Pendiente,
        Confirmada,
        Rechazada,
        Cancelada // la canceló su dueño (CR6), estando Pendiente o Confirmada
    }
}
