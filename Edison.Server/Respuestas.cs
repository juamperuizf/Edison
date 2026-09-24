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

        new Frame(ProtocolConstants.RES, cmd, cuerpo).Send(clientSocket);
    }

    // DATOS de la respuesta: "ER|<mensaje>"
    public static void EnviarError(Socket clientSocket, short cmd, string mensaje)
    {
        byte[] cuerpo = Encoding.UTF8.GetBytes(
            ProtocolConstants.STATUS_ERROR + ProtocolConstants.SEPARATOR + mensaje);

        new Frame(ProtocolConstants.RES, cmd, cuerpo).Send(clientSocket);
    }
}
