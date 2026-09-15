using System;
using System.Net.Sockets;

namespace Edison.Network;

public static class NetworkHelper
{
    // Envío completo que garantiza que todos los bytes salgan a la red
    public static void SendAll(Socket socket, byte[] datos)
    {
        int enviados = 0;
        int total = datos.Length;

        while (enviados < total)
        {
            int ahora = socket.Send(datos, enviados, total - enviados, SocketFlags.None);

            if (ahora == 0)
            {
                throw new SocketException((int)SocketError.ConnectionReset);
            }

            enviados += ahora;
        }
    }

    // Lectura exacta por buffer (Offset + While) para evitar fragmentación TCP
    public static byte[] ReadExactBytes(Socket socket, int largo)
    {
        byte[] datos = new byte[largo];
        int recibidos = 0;

        while (recibidos < largo)
        {
            int ahora = socket.Receive(datos, recibidos, largo - recibidos, SocketFlags.None);

            // Si Receive devuelve 0, el otro extremo cerró la conexión
            if (ahora == 0)
            {
                throw new SocketException((int)SocketError.ConnectionReset);
            }

            recibidos += ahora;
        }

        return datos;
    }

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
