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

    private const string RESERVA_CONFIRMADA = "Confirmada";

    // Registrar un pago y cerrarlo tocan dos servicios (la marca de la reserva y la tabla de pagos).
    // Se hacen de a uno para que dos pedidos simultáneos no se mezclen. Es estático porque el servicio
    // se crea por pedido.
    private static readonly SemaphoreSlim _turno = new SemaphoreSlim(1, 1);

    private readonly RepositorioPagos _repositorio;
    private readonly ClienteEdison _edison;
    private readonly NotificadorPagos _notificador;
    private readonly Configuracion _configuracion;

    public ServicioPagos(
        RepositorioPagos repositorio, ClienteEdison edison,
        NotificadorPagos notificador, Configuracion configuracion)
    {
        _repositorio = repositorio;
        _edison = edison;
        _notificador = notificador;
        _configuracion = configuracion;
    }

    // SGP1: registra una solicitud de pago para una reserva confirmada del usuario.
    public async Task<Respuesta<Pago>> RegistrarAsync(string nombreUsuario, int idReserva)
    {
        await _turno.WaitAsync();
        try
        {
            return await RegistrarEnTurnoAsync(nombreUsuario, idReserva);
        }
        finally
        {
            _turno.Release();
        }
    }

    private async Task<Respuesta<Pago>> RegistrarEnTurnoAsync(string nombreUsuario, int idReserva)
    {
        // Una reserva de otro usuario se responde igual que una inexistente: no se revela que existe.
        ReservaDto? reserva = await _edison.ObtenerReservaAsync(idReserva);
        if (reserva == null || reserva.NombreUsuario != nombreUsuario)
        {
            return Respuesta<Pago>.Fallo(TipoError.NoEncontrado, RESERVA_AJENA_O_INEXISTENTE);
        }

        // Una marca sin pago queda si el servidor principal marcó la reserva pero la respuesta no llegó a
        // tiempo. Como los pagos se registran de a uno, acá no puede ser de otro pedido en curso.
        if (reserva.PagoEnCurso && reserva.Estado == RESERVA_CONFIRMADA &&
            !(await _repositorio.ListarPorReservaAsync(idReserva)).Any(p => p.Estado != EstadoPago.Rechazado))
        {
            Console.WriteLine($"Reserva #{idReserva}: se libera una marca de pago en curso sin pago asociado.");
            await _edison.LiberarPagoAsync(idReserva);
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

    // SGP2: simula el procesamiento de un pago Pendiente. No hay medio de pago real: el resultado
    // se sortea según PorcentajeAcreditacion, salvo que el pedido lo elija (resultadoPedido).
    public async Task<Respuesta<Pago>> ProcesarAsync(
        string nombreUsuario, int idPago, EstadoPago? resultadoPedido)
    {
        Respuesta<Pago> cierre;

        await _turno.WaitAsync();
        try
        {
            cierre = await CerrarEnTurnoAsync(nombreUsuario, idPago, resultadoPedido);
        }
        finally
        {
            _turno.Release();
        }

        // SGP4: un pago acreditado se notifica automáticamente al servidor principal. Si la
        // notificación no sale (o están apagadas), el pago queda Acreditado y sin notificar: lo
        // toma después el reintento en segundo plano. Va fuera del turno para no frenar otros pagos.
        if (cierre.Ok && cierre.Valor!.Estado == EstadoPago.Acreditado)
        {
            cierre.Valor.Notificado =
                await _notificador.NotificarAsync(cierre.Valor) == ResultadoNotificacion.Entregada;
        }

        return cierre;
    }

    private async Task<Respuesta<Pago>> CerrarEnTurnoAsync(
        string nombreUsuario, int idPago, EstadoPago? resultadoPedido)
    {
        Respuesta<Pago> busqueda = await ObtenerAsync(nombreUsuario, idPago);
        if (!busqueda.Ok)
        {
            return busqueda;
        }

        Pago pago = busqueda.Valor!;
        if (pago.Estado != EstadoPago.Pendiente)
        {
            return Respuesta<Pago>.Fallo(
                TipoError.Conflicto, $"El pago ya fue procesado (estado: {pago.Estado}).");
        }

        if (resultadoPedido == EstadoPago.Pendiente)
        {
            return Respuesta<Pago>.Fallo(
                TipoError.Conflicto, "El resultado debe ser Acreditado o Rechazado.");
        }

        EstadoPago resultado = resultadoPedido ?? Sortear();

        // Rechazado: primero se libera la reserva en el servidor principal y recién después se
        // cierra el pago. Si el servidor principal está caído, la llamada falla acá, el pago sigue
        // Pendiente y se puede reintentar. Al revés, el pago quedaría Rechazado con la reserva
        // bloqueada por un pago que ya no existe.
        if (resultado == EstadoPago.Rechazado)
        {
            await _edison.LiberarPagoAsync(pago.IdReserva);
        }

        DateTime ahoraUtc = DateTime.UtcNow;
        if (!await _repositorio.MarcarProcesadoAsync(pago.Id, resultado, ahoraUtc))
        {
            // Otro pedido lo procesó entre la lectura de arriba y este UPDATE.
            return Respuesta<Pago>.Fallo(TipoError.Conflicto, "El pago ya fue procesado.");
        }

        pago.Estado = resultado;
        pago.FechaProcesamientoUtc = ahoraUtc;

        return Respuesta<Pago>.Exito(pago);
    }

    private EstadoPago Sortear()
    {
        // Random.Shared se puede usar desde varios requests a la vez.
        return Random.Shared.Next(100) < _configuracion.PorcentajeAcreditacion
            ? EstadoPago.Acreditado
            : EstadoPago.Rechazado;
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
