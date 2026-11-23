namespace Edison.Network.Entities
{
    // Estados posibles de una reserva de vehículo
    public enum EstadoReserva
    {
        Pendiente,
        Confirmada,
        Rechazada,
        Cancelada, // la canceló su dueño (CR6), estando Pendiente o Confirmada
        Vendida    // se acreditó su pago (SP1): pasó de Confirmada a venta y ya no cambia más
    }
}
