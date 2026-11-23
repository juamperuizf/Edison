using System.Net;
using Edison.Server.Grpc;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Edison.Server.Http;

// Arma el host web (Kestrel) que convive con el TcpListener del protocolo propio. El servidor
// principal queda escuchando en tres puertos:
//   - ServerPort: protocolo TCP propio, para el cliente de consola (igual que antes).
//   - GrpcPort:   gRPC, para los otros servicios de EDISON.
//   - HttpPort:   HTTP/1.1 común, para el webhook de pagos y /salud.
//
// gRPC necesita HTTP/2. Sin TLS, Kestrel no puede negociar HTTP/1.1 y HTTP/2 en un mismo puerto
// (esa negociación, ALPN, es parte de TLS), por eso cada protocolo tiene su puerto. Se usa HTTP
// común y no HTTPS porque todo corre dentro de la red interna de Docker.
internal static class HostHttp
{
    public const string RUTA_SALUD = "/salud";

    public static WebApplication Construir(
        IPAddress ip, int puertoGrpc, int puertoHttp, string tokenWebhookPagos, PublicadorEventos eventos)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();

        // Los mensajes informativos de ASP.NET por cada request taparían la consola del servidor,
        // que es donde se escribe 'q' para apagarlo. Se dejan solo advertencias y errores.
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.WebHost.ConfigureKestrel(opciones =>
        {
            opciones.Listen(ip, puertoGrpc, o => o.Protocols = HttpProtocols.Http2);
            opciones.Listen(ip, puertoHttp, o => o.Protocols = HttpProtocols.Http1);
        });

        builder.Services.AddGrpc();

        WebApplication app = builder.Build();

        app.MapGrpcService<ServicioEdisonGrpc>();
        app.MapGet(RUTA_SALUD, () => Results.Ok(new { estado = "ok" }));
        WebhookPagos.Mapear(app, tokenWebhookPagos, eventos);

        return app;
    }
}
