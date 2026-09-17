using System.Text;
using System.Threading;
using Edison.Network;

namespace Edison.Server;

using System;
using System.Net;
using System.Net.Sockets;

class Server
{
    private static int numeroDeCliente = 0;

    static void Main(string[] args)
    {

        // este seria el endpoint remoto de Client1 osea con el ip del json
        IPEndPoint localEndPoint = new IPEndPoint(IPAddress.Parse("127.0.0.1"), 8000);

        //remoto - cliente
        // IPEndPoint remoteEndPoint = new IPEndPoint(IPAddress.Parse("127.0.0.1"), 8000);

        //se define socket
        Socket serverSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        //Asocia endpoint local en sistema
        //para reservar el puerto y que no lo use otra aplicacion
        serverSocket.Bind(localEndPoint);
        Console.WriteLine($"Servidor asociado a: {localEndPoint.Address}:{localEndPoint.Port}");

        serverSocket.Listen(10);
        Console.WriteLine($"Escuchando en puerto: {localEndPoint.Port}");

        while (true)
        {

            Socket clientSocket = serverSocket.Accept();
            // accion bloqueante, no va a hacer nada de aca abajo hasta que llegue conexion.
            numeroDeCliente++;
            int numeroActual = numeroDeCliente;

            new Thread(() =>
                ManejarCliente(clientSocket, numeroActual)).Start();


        }
    }

    public static void ManejarCliente(Socket clientSocket, int numeroCliente)
    {
        Console.WriteLine($"[Cliente #{numeroCliente}] Conectado desde: {clientSocket.RemoteEndPoint}");
        bool conectado = true;
        while (conectado)
        {
            try
            {
                var dataHelper = new NetworkDataHelper(clientSocket);

                //lee el primner send
                byte[] largoBuffer = dataHelper.Receive(4);
                int largoMensaje = BitConverter.ToInt32(largoBuffer, 0);

                // lee el segundo send conociendo el largo
                byte[] mensajeBuffer = dataHelper.Receive(largoMensaje);
                string mensaje = Encoding.UTF8.GetString(mensajeBuffer);
                Console.WriteLine($"Message: {mensaje}");
            }
            catch (SocketException ex)
            {
                Console.WriteLine($"[Cliente #{numeroCliente}] Se ha desconectado ({ex.Message}).");
                conectado = false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Cliente #{numeroCliente}] Error inesperado: {ex.Message}");
                conectado = false;
            }

        }
        NetworkHelper.CerrarSocket(clientSocket);
    }
}