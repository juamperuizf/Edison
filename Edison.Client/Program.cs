using System.Configuration;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Edison.Network;

namespace Edison.Client;

class Program
{
    static async Task Main(string[] args)
    {
        TcpClient? tcpClient = null;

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

            IPAddress? remoteIp = (await Dns.GetHostAddressesAsync(ipServidor))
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

            // El constructor con el endpoint local hace el Bind a LocalIp:LocalPort,
            // igual que antes con el Socket.
            tcpClient = new TcpClient(localEndPoint);

            Console.WriteLine(
                $"Cliente asociado a: {tcpClient.Client.LocalEndPoint}");

            await tcpClient.ConnectAsync(remoteEndPoint);

            Console.WriteLine(
                $"Cliente conectado a: {remoteEndPoint}");

            // Un solo stream para toda la conexión; lo cierra el TcpClient al salir.
            ClientService servicio = new ClientService(tcpClient.GetStream());
            ClientUI ui = new ClientUI(servicio);

            await ui.EjecutarAsync();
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
        catch (VolverAlMenuException ex)
        {
            Console.WriteLine(ex.Message);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error inesperado: {ex.Message}");
        }
        finally
        {
            if (tcpClient != null)
            {
                tcpClient.Close();
            }
        }

        Console.WriteLine("Cliente finalizado.");
    }
}
