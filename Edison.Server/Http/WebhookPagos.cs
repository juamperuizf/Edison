using System.Security.Cryptography;
using System.Text;
using Edison.Network.Eventos;

namespace Edison.Server.Http;

// Cuerpo de la notificación que manda el servidor de pagos cuando acredita un pago.
public sealed record NotificacionPagoDto(int IdPago, int IdReserva, decimal Importe, DateTime Fecha);

// SP3: webhook de pagos. El servidor principal no le pregunta al de pagos si hubo novedades: es
// el de pagos el que llama a esta URL cuando un pago queda acreditado. Con esa notificación se
// registra la venta.
internal static class WebhookPagos
{
    public const string RUTA = "/webhooks/pagos";

    // El que llama tiene que mandar este encabezado con el token compartido.
    public const string ENCABEZADO_TOKEN = "X-Webhook-Token";

    public static void Mapear(WebApplication app, string tokenEsperado, PublicadorEventos eventos)
    {
        byte[] esperado = Encoding.UTF8.GetBytes(tokenEsperado);

        app.MapPost(RUTA, async (HttpRequest request, NotificacionPagoDto notificacion) =>
        {
            // Cualquiera que llegue a este puerto podría inventar una venta. El token compartido
            // prueba que el que llama es el servidor de pagos.
            if (!TokenValido(request, esperado))
            {
                return Results.Json(
                    new { error = "Token de webhook inválido." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            if (notificacion.IdPago <= 0 || notificacion.IdReserva <= 0 || notificacion.Importe <= 0)
            {
                return Results.BadRequest(new { error = "Datos inválidos en la notificación." });
            }

            ResultadoVenta resultado = await DbContext.Instance.RegistrarVentaAsync(
                notificacion.IdPago, notificacion.IdReserva, notificacion.Importe,
                notificacion.Fecha.ToUniversalTime());

            switch (resultado.Estado)
            {
                case EstadoRegistroVenta.Creada:
                    Venta venta = resultado.Venta!;
                    Console.WriteLine(
                        $"Venta #{venta.Id}: reserva #{venta.IdReserva} vendida por el pago #{venta.IdPago}.");

                    await eventos.PublicarVentaAsync(
                        new DatosVenta(venta.Id, venta.IdPago, venta.IdReserva, venta.IdModeloVehiculo,
                            venta.NombreModelo, venta.NombreUsuario, venta.Importe),
                        venta.FechaPagoUtc);

                    return Results.Created($"{RUTA}/{venta.IdPago}", ACuerpo(venta, false));

                case EstadoRegistroVenta.YaRegistrada:
                    // Idempotencia: la misma notificación responde bien y devuelve la misma venta,
                    // así el servidor de pagos puede reintentar sin miedo a duplicar.
                    Console.WriteLine(
                        $"Notificación repetida del pago #{notificacion.IdPago}: " +
                        $"la venta #{resultado.Venta!.Id} ya existía.");
                    return Results.Ok(ACuerpo(resultado.Venta, true));

                case EstadoRegistroVenta.ReservaInexistente:
                    return Results.NotFound(new { error = resultado.Mensaje });

                default:
                    return Results.Conflict(new { error = resultado.Mensaje });
            }
        });
    }

    // Comparación en tiempo constante: no revela, por cuánto tarda en responder, cuántos
    // caracteres del token eran correctos.
    private static bool TokenValido(HttpRequest request, byte[] esperado)
    {
        string recibido = request.Headers[ENCABEZADO_TOKEN].ToString();
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(recibido), esperado);
    }

    private static object ACuerpo(Venta venta, bool yaRegistrada)
    {
        return new
        {
            idVenta = venta.Id,
            idReserva = venta.IdReserva,
            idPago = venta.IdPago,
            usuario = venta.NombreUsuario,
            idModelo = venta.IdModeloVehiculo,
            nombreModelo = venta.NombreModelo,
            importe = venta.Importe,
            fechaPagoUtc = venta.FechaPagoUtc,
            yaRegistrada
        };
    }
}
