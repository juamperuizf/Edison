using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Edison.Network.Estadisticas;

namespace Edison.Estadisticas;

internal static class WebSocketEstadisticas
{
    private static readonly JsonSerializerOptions OpcionesJson = new(JsonSerializerDefaults.Web);

    public static async Task AtenderAsync(int id, HttpContext contexto, RepositorioEstadisticas repositorio,
        AvisosModelos avisos, IHostApplicationLifetime aplicacion)
    {
        if (id <= 0 || !contexto.WebSockets.IsWebSocketRequest)
        {
            contexto.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using CancellationTokenSource sesion = CancellationTokenSource.CreateLinkedTokenSource(
            contexto.RequestAborted, aplicacion.ApplicationStopping);
        // Suscribirse antes de consultar evita perder un cambio entre la consulta inicial y el primer envío.
        Channel<bool> suscripcion = avisos.Suscribir(id);
        try
        {
            EstadisticasModelo? inicial = await repositorio.ObtenerModeloAsync(id, sesion.Token);
            if (inicial == null)
            {
                contexto.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            using WebSocket socket = await contexto.WebSockets.AcceptWebSocketAsync();
            Task recibir = EsperarCierreAsync(socket, sesion.Token);
            Task enviar = EnviarEstadisticasAsync(socket, repositorio, inicial, suscripcion.Reader, sesion.Token);
            await Task.WhenAny(recibir, enviar);
            await sesion.CancelAsync();

            try
            {
                await Task.WhenAll(recibir, enviar);
            }
            catch (OperationCanceledException) when (sesion.IsCancellationRequested)
            {
                // Una tarea termina y cancela la espera de la otra.
            }

            if (socket.State == WebSocketState.CloseReceived)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Fin de la consulta",
                    contexto.RequestAborted);
            }
        }
        catch (OperationCanceledException) when (sesion.IsCancellationRequested)
        {
        }
        catch (WebSocketException)
        {
            // También se limpia la suscripción si el cliente pierde la conexión.
        }
        finally
        {
            avisos.Quitar(suscripcion);
        }
    }

    private static async Task EnviarEstadisticasAsync(WebSocket socket, RepositorioEstadisticas repositorio,
        EstadisticasModelo inicial, ChannelReader<bool> avisos, CancellationToken token)
    {
        EstadisticasModelo? actual = inicial;
        while (actual != null)
        {
            byte[] datos = JsonSerializer.SerializeToUtf8Bytes(actual, OpcionesJson);
            await socket.SendAsync(datos.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, token);
            await avisos.ReadAsync(token);
            actual = await repositorio.ObtenerModeloAsync(inicial.IdModelo, token);
        }
    }

    private static async Task EsperarCierreAsync(WebSocket socket, CancellationToken token)
    {
        byte[] buffer = new byte[256];
        bool cerrado = false;
        while (!cerrado)
        {
            ValueWebSocketReceiveResult resultado = await socket.ReceiveAsync(buffer.AsMemory(), token);
            cerrado = resultado.MessageType == WebSocketMessageType.Close;
        }
    }
}
