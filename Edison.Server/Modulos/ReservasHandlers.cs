using System.Globalization;
using System.Net.Sockets;
using System.Text;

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

        // Llega ya serializada desde DbContext, dentro del lock (ver DbContext.Reservar)
        string? reservaSerializada =
            DbContext.Instance.Reservar(sesion.NombreUsuario!, idModelo, out string mensajeError);

        if (reservaSerializada != null)
        {
            Respuestas.EnviarOk(clientSocket, cmd, Encoding.UTF8.GetBytes(reservaSerializada));
        }
        else
        {
            Respuestas.EnviarError(clientSocket, cmd, mensajeError);
        }
    }

    // Payload: IdReserva. Respuesta: OK|<Reserva.Serialize()> ya en estado Cancelada, o ER|<motivo>.
    // Solo se pueden cancelar reservas propias: el usuario sale de la sesión.
    public static void ManejarCancelarReserva(Socket clientSocket, short cmd, byte[] data, SesionCliente sesion)
    {
        int idReserva = int.Parse(Encoding.UTF8.GetString(data), CultureInfo.InvariantCulture);

        string? reservaSerializada =
            DbContext.Instance.CancelarReserva(sesion.NombreUsuario!, idReserva, out string mensajeError);

        if (reservaSerializada != null)
        {
            Respuestas.EnviarOk(clientSocket, cmd, Encoding.UTF8.GetBytes(reservaSerializada));
        }
        else
        {
            Respuestas.EnviarError(clientSocket, cmd, mensajeError);
        }
    }

    // Sin payload. Respuesta: OK si el usuario no tiene reservas, u OK|<una Reserva.Serialize() por línea>
    public static void ManejarMisReservas(Socket clientSocket, short cmd, SesionCliente sesion)
    {
        string reservas = DbContext.Instance.ObtenerReservasDeUsuario(sesion.NombreUsuario!);
        Respuestas.EnviarOk(clientSocket, cmd, Encoding.UTF8.GetBytes(reservas));
    }
}
