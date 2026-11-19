using Edison.Pagos.Datos;
using Edison.Pagos.Dominio;
using Edison.Pagos.Dtos;

namespace Edison.Pagos.Servicios;

// Reglas de negocio de los pagos. Los controladores solo traducen HTTP; todo lo que decide si un
// pago se puede registrar o consultar está acá.
public sealed class ServicioPagos
{
    private const string RESERVA_AJENA_O_INEXISTENTE =
        "No existe una reserva con ese id para tu usuario.";

    private readonly RepositorioPagos _repositorio;
    private readonly ClienteEdison _edison;

    public ServicioPagos(RepositorioPagos repositorio, ClienteEdison edison)
    {
        _repositorio = repositorio;
        _edison = edison;
    }

    // SGP1: registra una solicitud de pago para una reserva confirmada del usuario.
    public async Task<Respuesta<Pago>> RegistrarAsync(string nombreUsuario, int idReserva)
    {
        // Una reserva de otro usuario se responde igual que una inexistente: no se revela que existe.
        ReservaDto? reserva = await _edison.ObtenerReservaAsync(idReserva);
        if (reserva == null || reserva.NombreUsuario != nombreUsuario)
        {
            return Respuesta<Pago>.Fallo(TipoError.NoEncontrado, RESERVA_AJENA_O_INEXISTENTE);
        }

        // El servidor principal es el dueño de la reserva: valida que esté Confirmada y sin otro
        // pago, y la marca con pago en curso, todo en una sola transacción. Por eso no alcanza con
        // mirar el estado que devolvió ObtenerReserva: entre esa consulta y esta llamada pudo cambiar.
        (ReservaDto? asociada, string error) = await _edison.AsociarPagoAsync(idReserva, nombreUsuario);
        if (asociada == null)
        {
            return Respuesta<Pago>.Fallo(TipoError.Conflicto, error);
        }

        Pago pago = new Pago
        {
            IdReserva = asociada.Id,
            NombreUsuario = nombreUsuario,
            IdModelo = asociada.IdModelo,
            NombreModelo = asociada.NombreModelo,
            Importe = asociada.Precio, // el precio congelado en la reserva, no el actual del modelo
            Estado = EstadoPago.Pendiente,
            FechaSolicitudUtc = DateTime.UtcNow
        };

        try
        {
            return Respuesta<Pago>.Exito(await _repositorio.InsertarAsync(pago));
        }
        catch
        {
            // La reserva ya quedó marcada pero el pago no se pudo guardar: se deshace la marca para
            // que la reserva no quede bloqueada por un pago que no existe.
            await _edison.LiberarPagoAsync(idReserva);
            throw;
        }
    }

    // SGP3: estado de un pago. Solo se pueden ver los pagos propios.
    public async Task<Respuesta<Pago>> ObtenerAsync(string nombreUsuario, int idPago)
    {
        Pago? pago = await _repositorio.ObtenerAsync(idPago);

        return pago == null || pago.NombreUsuario != nombreUsuario
            ? Respuesta<Pago>.Fallo(TipoError.NoEncontrado, "No existe un pago con ese id para tu usuario.")
            : Respuesta<Pago>.Exito(pago);
    }

    public Task<List<Pago>> ListarDeUsuarioAsync(string nombreUsuario)
    {
        return _repositorio.ListarPorUsuarioAsync(nombreUsuario);
    }

    // SGP3: pagos asociados a una reserva (puede haber varios: los rechazados y el vigente).
    public async Task<Respuesta<List<Pago>>> ListarDeReservaAsync(string nombreUsuario, int idReserva)
    {
        ReservaDto? reserva = await _edison.ObtenerReservaAsync(idReserva);
        if (reserva == null || reserva.NombreUsuario != nombreUsuario)
        {
            return Respuesta<List<Pago>>.Fallo(TipoError.NoEncontrado, RESERVA_AJENA_O_INEXISTENTE);
        }

        return Respuesta<List<Pago>>.Exito(await _repositorio.ListarPorReservaAsync(idReserva));
    }
}
