using System.Net.WebSockets;
using Microsoft.AspNetCore.Authentication;

namespace Edison.Pagos.Catalogo;

internal static class WebSocketCatalogo
{
    public const string Ruta = "/ws/catalogo";
    public const string CookieJwt = "edison_catalogo";

    public static CookieOptions OpcionesCookie(HttpRequest solicitud)
    {
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = solicitud.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = Ruta
        };
    }

    public static async Task AtenderAsync(HttpContext contexto, CambiosCatalogo cambios, IHostApplicationLifetime aplicacion)
    {
        if (!contexto.WebSockets.IsWebSocketRequest)
        {
            contexto.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        string origen = contexto.Request.Headers.Origin.ToString();
        string esperado = $"{contexto.Request.Scheme}://{contexto.Request.Host}";
        if (origen.Length > 0 && !string.Equals(origen, esperado, StringComparison.OrdinalIgnoreCase))
        {
            contexto.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        using CancellationTokenSource sesion = CancellationTokenSource.CreateLinkedTokenSource(
            contexto.RequestAborted, aplicacion.ApplicationStopping);
        AuthenticateResult autenticacion = await contexto.AuthenticateAsync();
        if (autenticacion.Properties?.ExpiresUtc is DateTimeOffset vence)
        {
            TimeSpan restante = vence - DateTimeOffset.UtcNow;
            if (restante <= TimeSpan.Zero)
            {
                contexto.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            // En sesiones largas, el navegador puede abrir otra conexión con el mismo token.
            sesion.CancelAfter(restante > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : restante);
        }

        try
        {
            Task aviso = cambios.EsperarAviso();
            using WebSocket socket = await contexto.WebSockets.AcceptWebSocketAsync();
            Task recibir = EsperarCierreAsync(socket, sesion.Token);
            Task enviar = EnviarAvisosAsync(socket, cambios, aviso, sesion.Token);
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
        catch (WebSocketException)
        {
            // El navegador puede cerrar la pestaña o perder la conexión.
        }
    }

    private static async Task EnviarAvisosAsync(WebSocket socket, CambiosCatalogo cambios, Task aviso,
        CancellationToken token)
    {
        byte[] mensaje = "{\"tipo\":\"catalogo.actualizado\"}"u8.ToArray();
        while (!token.IsCancellationRequested)
        {
            await aviso.WaitAsync(token);
            aviso = cambios.EsperarAviso();
            await socket.SendAsync(mensaje.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, token);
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
