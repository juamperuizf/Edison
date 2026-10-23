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
    // la confirma o rechaza después el hilo de fondo del servidor.
    public static void ManejarReservar(Socket clientSocket, short cmd, byte[] data, SesionCliente sesion)
    {
        int idModelo = int.Parse(Encoding.UTF8.GetString(data), CultureInfo.InvariantCulture);

        Resultado<Reserva> resultado = DbContext.Instance
            .ReservarAsync(sesion.NombreUsuario!, idModelo)
            .GetAwaiter().GetResult();

        if (resultado.Ok)
        {
            Respuestas.EnviarOk(clientSocket, cmd,
                Encoding.UTF8.GetBytes(resultado.Valor!.Serialize()));
        }
        else
        {
            Respuestas.EnviarError(clientSocket, cmd, resultado.Error);
        }
    }

    // Payload: IdReserva. Respuesta: OK|<Reserva.Serialize()> ya en estado Cancelada, o ER|<motivo>.
    // Solo se pueden cancelar reservas propias: el usuario sale de la sesión.
    public static void ManejarCancelarReserva(Socket clientSocket, short cmd, byte[] data, SesionCliente sesion)
    {
        int idReserva = int.Parse(Encoding.UTF8.GetString(data), CultureInfo.InvariantCulture);

        Resultado<Reserva> resultado = DbContext.Instance
            .CancelarReservaAsync(sesion.NombreUsuario!, idReserva)
            .GetAwaiter().GetResult();

        if (resultado.Ok)
        {
            Respuestas.EnviarOk(clientSocket, cmd,
                Encoding.UTF8.GetBytes(resultado.Valor!.Serialize()));
        }
        else
        {
            Respuestas.EnviarError(clientSocket, cmd, resultado.Error);
        }
    }

    // Sin payload. Respuesta: OK si el usuario no tiene reservas, u OK|<una Reserva.Serialize() por línea>
    public static void ManejarMisReservas(Socket clientSocket, short cmd, SesionCliente sesion)
    {
        string reservas = DbContext.Instance.ObtenerReservasDeUsuarioAsync(sesion.NombreUsuario!)
            .GetAwaiter().GetResult();
        Respuestas.EnviarOk(clientSocket, cmd, Encoding.UTF8.GetBytes(reservas));
    }
}
