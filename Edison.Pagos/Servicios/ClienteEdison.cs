using System.Globalization;
using Edison.Grpc;
using Edison.Pagos.Dtos;
using Grpc.Core;

namespace Edison.Pagos.Servicios;

// El servidor principal no respondió una llamada gRPC (está caído, o tardó más que el plazo).
public sealed class ServidorPrincipalNoDisponibleException : Exception
{
    public ServidorPrincipalNoDisponibleException(Exception causa)
        : base("El servidor principal no está disponible.", causa)
    {
    }
}

// Única puerta de salida hacia el servidor principal por gRPC. Envuelve al cliente generado a
// partir de Protos/edison.proto (el "stub") para que el resto del servidor de pagos trabaje con
// sus propios tipos y no con los mensajes de Protobuf.
public sealed class ClienteEdison
{
    // Plazo de cada llamada. Sin plazo, un servidor principal colgado dejaría el request HTTP
    // esperando para siempre.
    private static readonly TimeSpan PLAZO = TimeSpan.FromSeconds(5);

    private readonly ServicioEdison.ServicioEdisonClient _cliente;

    public ClienteEdison(ServicioEdison.ServicioEdisonClient cliente)
    {
        _cliente = cliente;
    }

    public async Task<bool> ValidarCredencialesAsync(string nombreUsuario, string contrasena)
    {
        CredencialesReply respuesta = await LlamarAsync(() => _cliente.ValidarCredencialesAsync(
            new CredencialesRequest { NombreUsuario = nombreUsuario, Contrasena = contrasena },
            deadline: Plazo()));

        return respuesta.Validas;
    }

    public async Task<List<ModeloDto>> ListarModelosAsync()
    {
        ListarModelosReply respuesta = await LlamarAsync(() => _cliente.ListarModelosAsync(
            new ListarModelosRequest(), deadline: Plazo()));

        return respuesta.Modelos.Select(m => new ModeloDto(
            m.Id, m.Nombre, m.Descripcion, ADecimal(m.Precio), m.UnidadesDisponibles)).ToList();
    }

    public async Task<ReservaDto?> ObtenerReservaAsync(int idReserva)
    {
        ObtenerReservaReply respuesta = await LlamarAsync(() => _cliente.ObtenerReservaAsync(
            new ObtenerReservaRequest { IdReserva = idReserva }, deadline: Plazo()));

        return respuesta.Existe ? ADto(respuesta.Reserva) : null;
    }

    public async Task<List<ReservaDto>> ListarReservasDeUsuarioAsync(string nombreUsuario)
    {
        ListarReservasReply respuesta = await LlamarAsync(() => _cliente.ListarReservasDeUsuarioAsync(
            new ReservasDeUsuarioRequest { NombreUsuario = nombreUsuario }, deadline: Plazo()));

        return respuesta.Reservas.Select(ADto).ToList();
    }

    // Devuelve la reserva si quedó marcada con pago en curso, o el motivo por el que no se pudo.
    public async Task<(ReservaDto? Reserva, string Error)> AsociarPagoAsync(
        int idReserva, string nombreUsuario)
    {
        ResultadoPagoReply respuesta = await LlamarAsync(() => _cliente.AsociarPagoAsync(
            new AsociarPagoRequest { IdReserva = idReserva, NombreUsuario = nombreUsuario },
            deadline: Plazo()));

        return respuesta.Ok ? (ADto(respuesta.Reserva), string.Empty) : (null, respuesta.Error);
    }

    public async Task LiberarPagoAsync(int idReserva)
    {
        await LlamarAsync(() => _cliente.LiberarPagoAsync(
            new LiberarPagoRequest { IdReserva = idReserva }, deadline: Plazo()));
    }

    private static DateTime Plazo()
    {
        return DateTime.UtcNow.Add(PLAZO);
    }

    // Cualquier falla de transporte llega como RpcException (servidor caído, plazo vencido). Se
    // convierte en una excepción propia que Program.cs traduce a un 503.
    private static async Task<T> LlamarAsync<T>(Func<AsyncUnaryCall<T>> llamada)
    {
        try
        {
            return await llamada();
        }
        catch (RpcException ex)
        {
            throw new ServidorPrincipalNoDisponibleException(ex);
        }
    }

    private static ReservaDto ADto(ReservaMsg reserva)
    {
        return new ReservaDto(
            reserva.Id,
            reserva.NombreUsuario,
            reserva.IdModelo,
            reserva.NombreModelo,
            reserva.Estado,
            ADecimal(reserva.Precio),
            reserva.PagoEnCurso,
            DateTime.Parse(reserva.FechaSolicitud, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind));
    }

    // Los importes viajan como texto en el .proto (ver el comentario de ModeloMsg).
    private static decimal ADecimal(string valor)
    {
        return decimal.Parse(valor, CultureInfo.InvariantCulture);
    }
}
