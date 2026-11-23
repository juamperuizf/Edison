using System.Configuration;
using System.Globalization;
using System.Runtime.InteropServices;
using Edison.Network;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Edison.Comprobantes;

internal static class Program
{
    private static async Task<int> Main()
    {
        using CancellationTokenSource apagado = new();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            apagado.Cancel();
        };
        using PosixSignalRegistration? sigterm = OperatingSystem.IsLinux()
            ? PosixSignalRegistration.Create(PosixSignal.SIGTERM, contexto =>
            {
                contexto.Cancel = true;
                apagado.Cancel();
            })
            : null;

        try
        {
            ConnectionFactory factory = new()
            {
                HostName = SettingsManager.Read(ConfigKeys.RabbitMqHost),
                Port = int.Parse(SettingsManager.Read(ConfigKeys.RabbitMqPort), CultureInfo.InvariantCulture),
                UserName = SettingsManager.Read(ConfigKeys.RabbitMqUser),
                Password = SettingsManager.Read(ConfigKeys.RabbitMqPassword)
            };
            if (factory.Port is < 1 or > 65535)
                throw new ConfigurationErrorsException("RabbitMqPort debe estar entre 1 y 65535.");

            // Una ruta relativa parte de la carpeta del ejecutable, igual que en el servidor principal.
            string carpeta = Path.GetFullPath(
                SettingsManager.Read(ConfigKeys.ComprobantesPath), AppContext.BaseDirectory);
            GeneradorComprobantesVenta generador = new(carpeta);
            await ConsumidorComprobantes.EscucharAsync(factory, generador, apagado.Token);
            return 0;
        }
        catch (OperationCanceledException) when (apagado.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex) when (ex is ConfigurationErrorsException or FormatException or OverflowException
                                   or RabbitMQClientException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Error en el servicio de comprobantes: {ex.Message}");
            return 1;
        }
    }
}
