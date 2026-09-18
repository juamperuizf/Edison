using System.Text;
using Edison.Network;

namespace Edison.Client;

using System;
using System.Net;
using System.Net.Sockets;

class Client1
{
    static void Main(string[] args)
    {

        // tener en cuenta cambiar el IP local a el que diga el archivo json
        IPEndPoint localEndPoint = new IPEndPoint(IPAddress.Parse("127.0.0.1"), 0);

        //remoto - servidor
        IPEndPoint remoteEndPoint = new IPEndPoint(IPAddress.Parse("127.0.0.1"), 8000);

        //se define socket
        Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        //Asocia endpoint local en sistema
        //para reservar el puerto y que no lo use otra aplicacion
        socket.Bind(localEndPoint);
        Console.WriteLine($"Cliente asociado a: {localEndPoint.Port}");

        socket.Connect(remoteEndPoint);
        Console.WriteLine($"Cliente conectado a: {remoteEndPoint.Address}:{remoteEndPoint.Port}");
        
        bool conectado = true;
        
        while (conectado) 
        {
            Console.WriteLine("Mensaje ('exit' para salir):");
            string? message = Console.ReadLine();

            if (string.IsNullOrWhiteSpace(message)
                || message.Equals("exit"))
            {
                conectado = false;
                break;  
            }

            try
            {
                byte[] mensajeEnBytes = Encoding.UTF8.GetBytes(message);
                byte[] largoEnByte = BitConverter.GetBytes(mensajeEnBytes.Length);

                var dataHelper = new NetworkDataHelper(socket);
                dataHelper.Send(largoEnByte);
                dataHelper.Send(mensajeEnBytes);

            }
            catch (SocketException ex)
            {
                Console.WriteLine($"[Cliente] Error enviando datos: {ex.Message}");
                conectado = false;
            }
        }
        NetworkHelper.CerrarSocket(socket); 
    }
}