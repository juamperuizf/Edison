using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Edison.Network.Entities;

namespace Edison.Server.Modulos;

// Módulo de reservas (CR5, CR6, CR9). El usuario siempre sale de la sesión de la conexión, nunca del
// payload: Program.cs ya garantiza que hay sesión antes de llegar acá.
internal static class ReservasHandlers
{
    // Payload: IdModeloVehiculo. Respuesta: OK|<Reserva.Serialize()> con la reserva en estado Pendiente;
    // la confirma o rechaza después la tarea de fondo del servidor.
    public static async Task ManejarReservarAsync(NetworkStream stream, short cmd, byte[] data, SesionCliente sesion)
    {
        int idModelo = int.Parse(Encoding.UTF8.GetString(data), CultureInfo.InvariantCulture);

        Resultado<Reserva> resultado = await DbContext.Instance
            .ReservarAsync(sesion.NombreUsuario!, idModelo);

        if (resultado.Ok)
        {
            await Respuestas.EnviarOkAsync(stream, cmd,
                Encoding.UTF8.GetBytes(resultado.Valor!.Serialize()));
        }
        else
        {
            await Respuestas.EnviarErrorAsync(stream, cmd, resultado.Error);
        }
    }

    // Payload: IdReserva. Respuesta: OK|<Reserva.Serialize()> ya en estado Cancelada, o ER|<motivo>.
    // Solo se pueden cancelar reservas propias: el usuario sale de la sesión.
    public static async Task ManejarCancelarReservaAsync(NetworkStream stream, short cmd, byte[] data, SesionCliente sesion)
    {
        int idReserva = int.Parse(Encoding.UTF8.GetString(data), CultureInfo.InvariantCulture);

        Resultado<Reserva> resultado = await DbContext.Instance
            .CancelarReservaAsync(sesion.NombreUsuario!, idReserva);

        if (resultado.Ok)
        {
            await Respuestas.EnviarOkAsync(stream, cmd,
                Encoding.UTF8.GetBytes(resultado.Valor!.Serialize()));
        }
        else
        {
            await Respuestas.EnviarErrorAsync(stream, cmd, resultado.Error);
        }
    }

    // Sin payload. Respuesta: OK si el usuario no tiene reservas, u OK|<una Reserva.Serialize() por línea>
    public static async Task ManejarMisReservasAsync(NetworkStream stream, short cmd, SesionCliente sesion)
    {
        string reservas = await DbContext.Instance.ObtenerReservasDeUsuarioAsync(sesion.NombreUsuario!);
        await Respuestas.EnviarOkAsync(stream, cmd, Encoding.UTF8.GetBytes(reservas));
    }
}
