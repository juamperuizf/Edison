using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using Edison.Network.Estadisticas;

namespace Edison.Admin;

internal sealed class ClienteEstadisticas(HttpClient http)
{
    private const int MaximoMensaje = 16 * 1024;
    private static readonly JsonSerializerOptions OpcionesJson = new(JsonSerializerDefaults.Web);

    public async Task<EstadisticasGenerales> ConsultarGeneralesAsync(string? desde, string? hasta, string? top)
    {
        List<string> filtros = new();
        AgregarFiltro(filtros, "desde", desde);
        AgregarFiltro(filtros, "hasta", hasta);
        AgregarFiltro(filtros, "top", top);

        string ruta = "/api/estadisticas/general";
        if (filtros.Count > 0)
            ruta += "?" + string.Join("&", filtros);

        return await http.GetFromJsonAsync<EstadisticasGenerales>(ruta)
            ?? throw new InvalidDataException("El servidor devolvió una respuesta vacía.");
    }

    public Task ConectarModeloAsync(ClientWebSocket socket, int idModelo, CancellationToken token)
    {
        Uri direccionHttp = new(http.BaseAddress!, $"/ws/estadisticas/modelos/{idModelo}");
        UriBuilder direccionWebSocket = new(direccionHttp)
        {
            Scheme = direccionHttp.Scheme == "https" ? "wss" : "ws"
        };
        return socket.ConnectAsync(direccionWebSocket.Uri, token);
    }

    public async Task EscucharModeloAsync(ClientWebSocket socket, Action<EstadisticasModelo> mostrar, CancellationToken token)
    {
        byte[] buffer = new byte[4096];
        using MemoryStream mensaje = new();
        bool cerrado = false;
        while (!cerrado)
        {
            ValueWebSocketReceiveResult resultado = await socket.ReceiveAsync(buffer.AsMemory(), token);
            if (resultado.MessageType == WebSocketMessageType.Close)
            {
                cerrado = true;
                continue;
            }

            if (resultado.MessageType != WebSocketMessageType.Text || mensaje.Length + resultado.Count > MaximoMensaje)
                throw new InvalidDataException("Las estadísticas llegaron en un formato inesperado.");

            mensaje.Write(buffer, 0, resultado.Count);
            if (resultado.EndOfMessage)
            {
                mensaje.Position = 0;
                EstadisticasModelo estadisticas = JsonSerializer.Deserialize<EstadisticasModelo>(mensaje, OpcionesJson)
                    ?? throw new InvalidDataException("Las estadísticas del modelo llegaron vacías.");
                mostrar(estadisticas);
                mensaje.SetLength(0);
            }
        }
    }

    private static void AgregarFiltro(List<string> filtros, string nombre, string? valor)
    {
        if (!string.IsNullOrWhiteSpace(valor))
            filtros.Add(nombre + "=" + Uri.EscapeDataString(valor.Trim()));
    }
}
