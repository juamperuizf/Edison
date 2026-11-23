using System.Globalization;
using Edison.Grpc;
using Edison.Network.Entities;
using Grpc.Core;

namespace Edison.Server.Grpc;

// Implementación del contrato Protos/edison.proto. La clase base ServicioEdisonBase la genera el
// compilador de Protobuf a partir del .proto (es el "skeleton" del lado servidor).
//
// No tiene lógica propia: traduce cada llamada a una operación de DbContext, igual que hacen los
// handlers del protocolo TCP. Las reglas de negocio siguen viviendo en un solo lugar.
public sealed class ServicioEdisonGrpc : ServicioEdison.ServicioEdisonBase
{
    public override async Task<CredencialesReply> ValidarCredenciales(
        CredencialesRequest request, ServerCallContext context)
    {
        bool validas = await DbContext.Instance.ValidarLoginAsync(
            request.NombreUsuario, request.Contrasena);

        return new CredencialesReply { Validas = validas };
    }

    public override async Task<ListarModelosReply> ListarModelos(
        ListarModelosRequest request, ServerCallContext context)
    {
        ListarModelosReply respuesta = new ListarModelosReply();

        foreach (ModeloVehiculo modelo in await DbContext.Instance.ObtenerModelosAsync())
        {
            respuesta.Modelos.Add(new ModeloMsg
            {
                Id = modelo.Id,
                Nombre = modelo.NombreModelo,
                Descripcion = modelo.Descripcion,
                Precio = modelo.Precio.ToString(CultureInfo.InvariantCulture),
                FechaEntrega = modelo.FechaEntregaPrometida.ToString("O", CultureInfo.InvariantCulture),
                StockInicial = modelo.StockInicial,
                UnidadesDisponibles = modelo.UnidadesDisponibles,
                UnidadesReservadas = modelo.UnidadesReservadas
            });
        }

        return respuesta;
    }

    public override async Task<ObtenerReservaReply> ObtenerReserva(
        ObtenerReservaRequest request, ServerCallContext context)
    {
        Reserva? reserva = await DbContext.Instance.ObtenerReservaPorIdAsync(request.IdReserva);

        return reserva == null
            ? new ObtenerReservaReply { Existe = false }
            : new ObtenerReservaReply { Existe = true, Reserva = AMensaje(reserva) };
    }

    public override async Task<ListarReservasReply> ListarReservasDeUsuario(
        ReservasDeUsuarioRequest request, ServerCallContext context)
    {
        ListarReservasReply respuesta = new ListarReservasReply();

        foreach (Reserva reserva in
                 await DbContext.Instance.ObtenerListaReservasDeUsuarioAsync(request.NombreUsuario))
        {
            respuesta.Reservas.Add(AMensaje(reserva));
        }

        return respuesta;
    }

    public override async Task<ResultadoPagoReply> AsociarPago(
        AsociarPagoRequest request, ServerCallContext context)
    {
        Resultado<Reserva> resultado = await DbContext.Instance.AsociarPagoAsync(
            request.IdReserva, request.NombreUsuario);

        return AResultado(resultado);
    }

    public override async Task<ResultadoPagoReply> LiberarPago(
        LiberarPagoRequest request, ServerCallContext context)
    {
        Resultado<Reserva> resultado = await DbContext.Instance.LiberarPagoAsync(request.IdReserva);

        return AResultado(resultado);
    }

    private static ResultadoPagoReply AResultado(Resultado<Reserva> resultado)
    {
        return resultado.Ok
            ? new ResultadoPagoReply { Ok = true, Reserva = AMensaje(resultado.Valor!) }
            : new ResultadoPagoReply { Ok = false, Error = resultado.Error };
    }

    private static ReservaMsg AMensaje(Reserva reserva)
    {
        return new ReservaMsg
        {
            Id = reserva.Id,
            NombreUsuario = reserva.NombreUsuario,
            IdModelo = reserva.IdModeloVehiculo,
            NombreModelo = reserva.NombreModelo,
            Estado = reserva.Estado.ToString(),
            Precio = reserva.Precio.ToString(CultureInfo.InvariantCulture),
            PagoEnCurso = reserva.PagoEnCurso,
            FechaSolicitud = reserva.FechaSolicitud.ToString("O", CultureInfo.InvariantCulture),
            UltimaActualizacion = reserva.UltimaActualizacion.ToString("O", CultureInfo.InvariantCulture)
        };
    }
}
