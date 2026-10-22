using System.Net.Sockets;
using System.Text;
using Edison.Network;

namespace Edison.Server;

// Arma y envía las tramas RES del servidor. Está separada de Program.cs para que los handlers de
// cada módulo (por ejemplo AutenticacionHandlers) respondan con el mismo formato sin depender de Server.
internal static class Respuestas
{
    // DATOS de la respuesta: "OK" si no hay payload, o "OK|<payload>" si lo hay
    public static void EnviarOk(Socket clientSocket, short cmd, byte[] datos)
    {
        byte[] prefijo = Encoding.UTF8.GetBytes(
            datos.Length == 0
                ? ProtocolConstants.STATUS_OK
                : ProtocolConstants.STATUS_OK + ProtocolConstants.SEPARATOR);

        byte[] cuerpo = new byte[prefijo.Length + datos.Length];
        prefijo.CopyTo(cuerpo, 0);
        datos.CopyTo(cuerpo, prefijo.Length);

        // Puente temporal: se reemplaza por await cuando el servidor pase a async.
        // ownsSocket: false para que cerrar el stream no cierre la conexión.
        using NetworkStream stream = new NetworkStream(clientSocket, ownsSocket: false);
        new Frame(ProtocolConstants.RES, cmd, cuerpo).SendAsync(stream).GetAwaiter().GetResult();
    }

    // DATOS de la respuesta: "ER|<mensaje>"
    public static void EnviarError(Socket clientSocket, short cmd, string mensaje)
    {
        byte[] cuerpo = Encoding.UTF8.GetBytes(
            ProtocolConstants.STATUS_ERROR + ProtocolConstants.SEPARATOR + mensaje);

        // Puente temporal: se reemplaza por await cuando el servidor pase a async.
        using NetworkStream stream = new NetworkStream(clientSocket, ownsSocket: false);
        new Frame(ProtocolConstants.RES, cmd, cuerpo).SendAsync(stream).GetAwaiter().GetResult();
    }
}
