using System;
using System.Net.Sockets;

namespace Edison.Network;

public static class NetworkHelper
{
    public static void CerrarSocket(Socket socket)
    {
        try
        {
            socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception)
        {
            // Se ignora si el otro extremo ya cerró la conexión
        }
        finally
        {
            socket.Close();
        }
    }
}
