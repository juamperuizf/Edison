using System.Text;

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
            string message = Console.ReadLine();

            if (string.IsNullOrWhiteSpace(message)
                || message.Equals("exit"))
            {
                conectado = false;
                break;  
            }
            try
            {
            byte[] largoEnByte = BitConverter.GetBytes(message.Length);
            byte[] mensajeEnBytes = Encoding.UTF8.GetBytes(message);

            socket.Send(largoEnByte);
            socket.Send(mensajeEnBytes);

            //Console.WriteLine("Mande un mensaje");
        }
    }
    public void Send(byte[] datos)
    {
        int enviados = 0;
        while (enviados < datos.Length)
        {
            int ahora = _socket.Send(datos, enviados, datos.Length - enviados, SocketFlags.None);

            if (ahora == 0)
            {
                throw new SocketException((int)SocketError.ConnectionReset);
            }
            enviados += ahora;
        }
    }
}