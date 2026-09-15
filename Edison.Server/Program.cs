using System.Net.Http.Json;
using System.Text;
using System.Threading;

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
        Console.WriteLine($"Cliente asociado a: {localEndPoint.Address}:{localEndPoint.Port}");

        serverSocket.Listen(1);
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

    public void ManejarCliente(Socket clientSocket, int numeroCliente)
    {
        Console.WriteLine($"[Cliente #{numeroCliente}] Conectado desde: {clientSocket.RemoteEndPoint}");
        bool conectado = true;
        while (conectado) 
        {
            try
            {
                //lee el primner send
                byte[] largoBuffer = new byte[4];
                clientSocket.Receive(largoBuffer);
                int largo = BitConverter.ToInt32(largoBuffer, 0);

                // lee el segundo send conociendo el largo
                byte[] mensajeBuffer = new byte[largo];
                int bytesLeidos = clientSocket.Receive(mensajeBuffer);
                string message = Encoding.UTF8.GetString(mensajeBuffer, 0, bytesLeidos);

                Console.WriteLine($"Message: {message}");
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
        
        CerrarSocket(clientSocket);
    }

    public byte[] Receive(Socket socket, int largo)
    {
        byte[] datos = new byte[largo];
        int recibidos = 0;
        
        while (recibidos < largo)
        {
            int ahora = socket.Receive(datos, recibidos, largo - recibidos, SocketFlags.None);

            if (ahora == 0)
            {
                throw new SocketException((int)SocketError.ConnectionReset);
            }
            recibidos += ahora;
        }

        return datos;
    }
    private static void CerrarSocket(Socket socket)
    {
        try
        {
            socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception)
        {
            // Ignorar si el socket ya fue cerrado por la otra parte
        }
        finally
        {
            socket.Close();
        }
    }
}