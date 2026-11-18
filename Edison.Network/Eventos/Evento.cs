namespace Edison.Network.Eventos;

public sealed record Evento<T>(Guid IdEvento, string Tipo, DateTimeOffset FechaUtc, T Datos);

public sealed record DatosReserva(int IdReserva, int IdModelo);

public sealed record DatosModelo(int IdModelo);

public sealed record DatosVenta(
    int IdVenta,
    int IdPago,
    int IdReserva,
    int IdModelo,
    string NombreModelo,
    string Comprador,
    decimal Importe);
