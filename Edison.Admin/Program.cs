using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Edison.Network;
using Edison.Network.Estadisticas;

namespace Edison.Admin;

internal static class Program
{
    private static async Task Main()
    {
        string url = SettingsManager.Read(ConfigKeys.EstadisticasUrl, "http://127.0.0.1:8081");
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? direccion) || direccion.Scheme is not ("http" or "https"))
        {
            Console.WriteLine($"Configurá {ConfigKeys.EstadisticasUrl} con una dirección HTTP válida.");
            return;
        }

        using HttpClient http = new() { BaseAddress = direccion };
        ClienteEstadisticas cliente = new(http);
        bool salir = false;
        while (!salir)
        {
            Console.WriteLine();
            Console.WriteLine("EDISON - Administración");
            Console.WriteLine("1 - Estadísticas en vivo de un modelo");
            Console.WriteLine("2 - Estadísticas generales");
            Console.WriteLine("0 - Salir");
            Console.Write("Opción: ");

            try
            {
                switch (Console.ReadLine()?.Trim())
                {
                    case "1":
                        await VerModeloAsync(cliente);
                        break;
                    case "2":
                        await VerGeneralesAsync(cliente);
                        break;
                    case "0":
                    case null:
                        salir = true;
                        break;
                    default:
                        Console.WriteLine("Opción inválida.");
                        break;
                }
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
            {
                Console.WriteLine("Revisá las fechas y el límite del ranking.");
            }
            catch (Exception ex) when (ex is HttpRequestException or WebSocketException or IOException
                                       or JsonException or OperationCanceledException)
            {
                Console.WriteLine($"No se pudo consultar Estadísticas: {ex.Message}");
            }
        }
    }

    private static async Task VerModeloAsync(ClienteEstadisticas cliente)
    {
        Console.Write("ID del modelo (0 para volver): ");
        string? opcion = Console.ReadLine()?.Trim();
        if (opcion is "0" or null)
            return;
        if (!int.TryParse(opcion, out int idModelo) || idModelo <= 0)
        {
            Console.WriteLine("Ingresá un ID válido.");
            return;
        }

        using ClientWebSocket socket = new();
        using (CancellationTokenSource conexion = new(TimeSpan.FromSeconds(8)))
        {
            await cliente.ConectarModeloAsync(socket, idModelo, conexion.Token);
        }

        Console.WriteLine("Estadísticas en vivo. Presioná Enter para volver al menú.");
        using CancellationTokenSource escucha = new();
        Task recibir = cliente.EscucharModeloAsync(socket, MostrarModelo, escucha.Token);
        Task<string?> volver = Task.Run(Console.ReadLine);
        await Task.WhenAny(recibir, volver);

        using CancellationTokenSource cierre = new(TimeSpan.FromSeconds(2));
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Fin de la consulta", cierre.Token);

            await recibir.WaitAsync(cierre.Token);
        }
        catch (OperationCanceledException) when (cierre.IsCancellationRequested)
        {
            socket.Abort();
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or JsonException)
        {
            Console.WriteLine($"Terminó la consulta en vivo: {ex.Message}");
        }
        finally
        {
            await escucha.CancelAsync();
            await recibir.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (!volver.IsCompleted)
            {
                Console.WriteLine("Se cerró la conexión. Presioná Enter para volver al menú.");
                await volver;
            }
        }
    }

    private static void MostrarModelo(EstadisticasModelo modelo)
    {
        Console.WriteLine();
        Console.WriteLine($"[{modelo.IdModelo}] {modelo.NombreModelo}");
        Console.WriteLine($"Reservas confirmadas: {modelo.ReservasConfirmadas}");
        Console.WriteLine($"Ventas acreditadas: {modelo.VentasAcreditadas}");
        Console.WriteLine($"Total facturado: {modelo.TotalFacturado}");
    }

    private static async Task VerGeneralesAsync(ClienteEstadisticas cliente)
    {
        Console.Write("Desde (yyyy-MM-dd, Enter sin filtro): ");
        string? desde = Console.ReadLine();
        Console.Write("Hasta (yyyy-MM-dd, Enter sin filtro): ");
        string? hasta = Console.ReadLine();
        Console.Write("Cantidad de modelos en el ranking (Enter para ver todos): ");
        string? top = Console.ReadLine();

        EstadisticasGenerales estadisticas = await cliente.ConsultarGeneralesAsync(desde, hasta, top);
        Console.WriteLine();
        Console.WriteLine($"Ventas acreditadas: {estadisticas.VentasAcreditadas}");
        Console.WriteLine($"Total facturado: {estadisticas.TotalFacturado}");
        Console.WriteLine("Ranking de modelos vendidos:");
        if (estadisticas.Ranking.Count == 0)
            Console.WriteLine("No hay ventas para la consulta.");
        foreach (ModeloEnRanking modelo in estadisticas.Ranking)
        {
            Console.WriteLine($"[{modelo.IdModelo}] {modelo.NombreModelo}: {modelo.VentasAcreditadas} ventas, {modelo.TotalFacturado} facturado.");
        }
    }
}
