using System.Configuration;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Edison.Network;

namespace Edison.Client;

class Program
{
    static void Main(string[] args)
    {
        Socket? clientSocket = null;

        try
        {
            IPAddress localIp =
                IPAddress.Parse(SettingsManager.Read(ConfigKeys.LocalIp));

            int localPort =
                int.Parse(SettingsManager.Read(ConfigKeys.LocalPort, "0"));

            string ipPorDefecto = SettingsManager.Read(ConfigKeys.ServerIp);

            Console.Write($"IP o nombre del servidor (Enter para usar {ipPorDefecto}): ");
            string? ipIngresada = Console.ReadLine();

            string ipServidor = string.IsNullOrWhiteSpace(ipIngresada)
                ? ipPorDefecto
                : ipIngresada.Trim();

            IPAddress? remoteIp = Dns.GetHostAddresses(ipServidor)
                .FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork);

            if (remoteIp == null)
            {
                throw new ConfigurationErrorsException(
                    $"No se encontró una dirección IPv4 para '{ipServidor}'.");
            }
            
            int remotePort =
                int.Parse(SettingsManager.Read(ConfigKeys.ServerPort));

            if (localPort < 0 || localPort > 65535)
            {
                throw new ConfigurationErrorsException(
                    "LocalPort debe estar entre 0 y 65535.");
            }

            if (remotePort < 1 || remotePort > 65535)
            {
                throw new ConfigurationErrorsException(
                    "ServerPort debe estar entre 1 y 65535.");
            }

            if (localIp.AddressFamily != AddressFamily.InterNetwork)
            {
                throw new ConfigurationErrorsException(
                    "Las direcciones configuradas deben ser IPv4.");
            }

            IPEndPoint localEndPoint =
                new IPEndPoint(localIp, localPort);

            IPEndPoint remoteEndPoint =
                new IPEndPoint(remoteIp, remotePort);

            clientSocket = new Socket(
                AddressFamily.InterNetwork,
                SocketType.Stream,
                ProtocolType.Tcp);

            clientSocket.Bind(localEndPoint);

            Console.WriteLine(
                $"Cliente asociado a: {clientSocket.LocalEndPoint}");

            clientSocket.Connect(remoteEndPoint);

            Console.WriteLine(
                $"Cliente conectado a: {remoteEndPoint}");

            ClientService servicio = new ClientService(clientSocket);
            ClientUI ui = new ClientUI(servicio);

            ui.Ejecutar();
        }
        catch (ConfigurationErrorsException ex)
        {
            Console.WriteLine($"Error de configuración: {ex.Message}");
        }
        catch (FormatException ex)
        {
            Console.WriteLine($"Dato con formato inválido: {ex.Message}");
        }
        catch (OverflowException ex)
        {
            Console.WriteLine($"Número fuera de rango: {ex.Message}");
        }
        catch (SocketException ex)
        {
            Console.WriteLine($"Error de conexión: {ex.Message}");
        }
        catch (ProtocolException ex)
        {
            Console.WriteLine($"Error de protocolo, se cierra la conexión: {ex.Message}");
        }
        catch (IOException ex)
        {
            Console.WriteLine($"Error de comunicación: {ex.Message}");
        }
        catch (OperationCanceledException ex)
        {
            Console.WriteLine(ex.Message);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error inesperado: {ex.Message}");
        }
        finally
        {
            if (clientSocket != null)
            {
                NetworkHelper.CerrarSocket(clientSocket);
            }
        }

        Console.WriteLine("Cliente finalizado.");
    }
}
