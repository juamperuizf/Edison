namespace Edison.Network.Estadisticas;

public sealed record EstadisticasModelo(
    int IdModelo, string NombreModelo, long ReservasConfirmadas, long VentasAcreditadas, decimal TotalFacturado);
