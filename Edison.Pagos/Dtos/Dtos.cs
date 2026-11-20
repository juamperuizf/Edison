using Edison.Pagos.Dominio;

namespace Edison.Pagos.Dtos;

// Objetos que viajan como JSON por la API REST. Están separados de las clases de dominio para que
// la forma del JSON no cambie por accidente al tocar el dominio.

// POST /api/sesiones
public sealed record CredencialesDto(string? Usuario, string? Contrasena);

public sealed record SesionDto(string Token, string Usuario, DateTime ExpiraUtc);

// POST /api/pagos
public sealed record SolicitudPagoDto(int IdReserva);

// POST /api/pagos/{id}/procesamientos. El cuerpo es opcional: sin él, el resultado se sortea.
// Resultado permite elegirlo ("Acreditado" o "Rechazado") para poder demostrar los dos caminos.
public sealed record ProcesamientoDto(EstadoPago? Resultado);

// Cuerpo de toda respuesta de error: { "error": "..." }
public sealed record ErrorDto(string Error);

public sealed record ModeloDto(
    int Id, string Nombre, string Descripcion, decimal Precio, int UnidadesDisponibles);

public sealed record ReservaDto(
    int Id, string NombreUsuario, int IdModelo, string NombreModelo, string Estado,
    decimal Precio, bool PagoEnCurso, DateTime FechaSolicitud);

public sealed record PagoDto(
    int Id, int IdReserva, int IdModelo, string NombreModelo, decimal Importe,
    EstadoPago Estado, DateTime FechaSolicitudUtc, DateTime? FechaProcesamientoUtc, bool Notificado)
{
    public static PagoDto Desde(Pago pago)
    {
        return new PagoDto(
            pago.Id, pago.IdReserva, pago.IdModelo, pago.NombreModelo, pago.Importe,
            pago.Estado, pago.FechaSolicitudUtc, pago.FechaProcesamientoUtc, pago.Notificado);
    }
}
