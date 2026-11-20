using System.Net.Http.Json;
using Edison.Pagos.Datos;
using Edison.Pagos.Dominio;

namespace Edison.Pagos.Servicios;

// SGP4: avisa al servidor principal que un pago quedó acreditado, llamando a su webhook
// (POST /webhooks/pagos). Es la parte "cliente" del webhook; la que recibe está en
// Edison.Server/Http/WebhookPagos.cs.
//
// Se usa un webhook y no una llamada gRPC porque es una notificación de algo que ya pasó: el pago
// ya está acreditado y eso no depende de la respuesta. Por eso se puede apagar por configuración
// y reintentar más tarde sin afectar al pago.
public enum ResultadoNotificacion
{
    Entregada,    // el servidor principal confirmó que la recibió
    Rechazada,    // el servidor principal respondió, pero con un error: repetirla no cambia nada
    SinRespuesta, // el servidor principal no respondió: vale la pena reintentar
    Desactivada   // las notificaciones están apagadas por configuración
}

public sealed class NotificadorPagos
{
    public const string NOMBRE_CLIENTE_HTTP = "webhook-pagos";

    // Tiene que coincidir con WebhookPagos.ENCABEZADO_TOKEN del servidor principal.
    private const string ENCABEZADO_TOKEN = "X-Webhook-Token";

    private readonly IHttpClientFactory _fabricaHttp;
    private readonly RepositorioPagos _repositorio;
    private readonly Configuracion _configuracion;

    public NotificadorPagos(
        IHttpClientFactory fabricaHttp, RepositorioPagos repositorio, Configuracion configuracion)
    {
        _fabricaHttp = fabricaHttp;
        _repositorio = repositorio;
        _configuracion = configuracion;
    }

    // Nunca lanza por un problema de red: que la notificación falle no es un error del pago.
    public async Task<ResultadoNotificacion> NotificarAsync(
        Pago pago, CancellationToken cancelacion = default)
    {
        if (!_configuracion.NotificacionesActivas)
        {
            return ResultadoNotificacion.Desactivada;
        }

        try
        {
            using HttpRequestMessage pedido = new HttpRequestMessage(
                HttpMethod.Post, _configuracion.UrlWebhook);
            pedido.Headers.Add(ENCABEZADO_TOKEN, _configuracion.TokenWebhook);
            pedido.Content = JsonContent.Create(new
            {
                idPago = pago.Id,
                idReserva = pago.IdReserva,
                importe = pago.Importe,
                fecha = pago.FechaProcesamientoUtc
            });

            HttpClient cliente = _fabricaHttp.CreateClient(NOMBRE_CLIENTE_HTTP);
            using HttpResponseMessage respuesta = await cliente.SendAsync(pedido, cancelacion);

            if (respuesta.IsSuccessStatusCode)
            {
                // 201 (venta creada) o 200 (ya estaba registrada): en los dos casos el servidor
                // principal tiene la venta, así que el pago queda notificado.
                await _repositorio.MarcarNotificadoAsync(pago.Id);
                Console.WriteLine($"Pago #{pago.Id}: notificado al servidor principal.");
                return ResultadoNotificacion.Entregada;
            }

            string detalle = await respuesta.Content.ReadAsStringAsync(cancelacion);
            Console.WriteLine(
                $"Pago #{pago.Id}: el servidor principal rechazó la notificación " +
                $"({(int)respuesta.StatusCode}): {detalle}");

            // Un 5xx es una falla del servidor principal y puede andar más tarde. Un 4xx es una
            // respuesta sobre esta notificación en particular: repetirla da lo mismo.
            return (int)respuesta.StatusCode >= 500
                ? ResultadoNotificacion.SinRespuesta
                : ResultadoNotificacion.Rechazada;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Servidor principal caído o sin responder a tiempo: queda para el reintento.
            Console.WriteLine($"Pago #{pago.Id}: no se pudo notificar ({ex.Message}).");
            return ResultadoNotificacion.SinRespuesta;
        }
    }
}
