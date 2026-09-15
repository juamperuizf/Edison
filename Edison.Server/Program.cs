using System.Text;

namespace Edison.Server;

using System;
using System.Net;
using System.Net.Sockets;

class Server
{
    static void Main(string[] args)
    {
        
        // este seria el endpoint remoto de Client1 osea con el ip del json
        IPEndPoint localEndPoint = new IPEndPoint(IPAddress.Parse("127.0.0.1"), 8000);
        
        //remoto - cliente
        // IPEndPoint remoteEndPoint = new IPEndPoint(IPAddress.Parse("127.0.0.1"), 8000);
        
        //se define socket
        Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        
        //Asocia endpoint local en sistema
        //para reservar el puerto y que no lo use otra aplicacion
        socket.Bind(localEndPoint);
        Console.WriteLine($"Cliente asociado a: {localEndPoint.Address}:{localEndPoint.Port}");

        socket.Listen(1);
        Console.WriteLine($"Escuchando en puerto: {localEndPoint.Port}");
        
        Socket clientSocket = socket.Accept();
        // accion bloqueante, no va a hacer nada de aca abajo hasta que llegue conexion.
        
        Console.WriteLine($"Se conecto un cliente: {clientSocket.RemoteEndPoint}");
        
        //lee el primner send
        byte[] largoBuffer = new byte[4];
        clientSocket.Receive(largoBuffer); 
        int largo = BitConverter.ToInt32(largoBuffer, 0); 
        
        // lee el segundo send conociendo el largo
        byte[] mensajeBuffer = new byte[largo];
        int bytesLeidos = clientSocket.Receive(mensajeBuffer); 
        string message = Encoding.UTF8.GetString(mensajeBuffer, 0, bytesLeidos);
        
        Console.WriteLine($"Message: {message}");
        
        Console.ReadLine();
    }
}