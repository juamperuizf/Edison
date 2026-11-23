using System.Text.Json;
using Edison.Network.Eventos;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace Edison.Estadisticas;

internal sealed class ConsumidorEstadisticas(
    ConnectionFactory factory, AvisosModelos avisos, ILogger<ConsumidorEstadisticas> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions OpcionesJson = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan EsperaReconexion = TimeSpan.FromSeconds(5);

    // Si RabbitMQ no está disponible se reintenta. Sin esto la excepción apagaría todo el servidor web.
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await EscucharAsync(token);
            }
            catch (Exception ex) when (ex is RabbitMQClientException or IOException ||
                                       (ex is OperationCanceledException && !token.IsCancellationRequested))
            {
                logger.LogWarning("No se pudo conectar con RabbitMQ, se vuelve a intentar: {Detalle}", ex.Message);
                await Task.Delay(EsperaReconexion, token);
            }
        }
    }

    private async Task EscucharAsync(CancellationToken token)
    {
        await using IConnection conexion = await factory.CreateConnectionAsync(token);
        await using IChannel canal = await conexion.CreateChannelAsync(cancellationToken: token);

        await canal.ExchangeDeclareAsync(TopologiaEventos.Exchange, ExchangeType.Topic,
            durable: true, autoDelete: false, cancellationToken: token);
        await canal.QueueDeclareAsync(TopologiaEventos.ColaEstadisticas,
            durable: true, exclusive: false, autoDelete: false, cancellationToken: token);
        foreach (string clave in new[]
                 {
                     TopologiaEventos.ReservaConfirmada, TopologiaEventos.ReservaCancelada,
                     TopologiaEventos.VentaConfirmada
                 })
        {
            await canal.QueueBindAsync(TopologiaEventos.ColaEstadisticas, TopologiaEventos.Exchange,
                clave, cancellationToken: token);
        }

        AsyncEventingBasicConsumer consumidor = new(canal);
        consumidor.ReceivedAsync += (_, entrega) => ProcesarAsync(canal, entrega, token);
        await canal.BasicConsumeAsync(TopologiaEventos.ColaEstadisticas, autoAck: false,
            consumer: consumidor, cancellationToken: token);
        logger.LogInformation("Escuchando la cola {Cola}.", TopologiaEventos.ColaEstadisticas);

        await Task.Delay(Timeout.InfiniteTimeSpan, token);
    }

    private async Task ProcesarAsync(IChannel canal, BasicDeliverEventArgs entrega, CancellationToken token)
    {
        // A Estadísticas le alcanza el ID del modelo. Los demás datos se consultan en MySQL.
        Evento<DatosModelo>? cambio = LeerCambio(entrega.Body.Span);
        if (cambio == null || cambio.Tipo != entrega.RoutingKey)
        {
            logger.LogWarning("Se descartó un mensaje inválido de la cola de estadísticas.");
            await canal.BasicNackAsync(entrega.DeliveryTag, multiple: false, requeue: false, cancellationToken: token);
            return;
        }

        logger.LogInformation("Cambio recibido para el modelo {IdModelo}: {Tipo}.", cambio.Datos.IdModelo, cambio.Tipo);
        avisos.Avisar(cambio.Datos.IdModelo);
        await canal.BasicAckAsync(entrega.DeliveryTag, multiple: false, cancellationToken: token);
    }

    private static Evento<DatosModelo>? LeerCambio(ReadOnlySpan<byte> cuerpo)
    {
        try
        {
            Evento<DatosModelo>? cambio = JsonSerializer.Deserialize<Evento<DatosModelo>>(cuerpo, OpcionesJson);
            if (cambio?.Datos is not { IdModelo: > 0 } || cambio.IdEvento == Guid.Empty || cambio.FechaUtc == default)
                return null;

            return cambio.Tipo is TopologiaEventos.ReservaConfirmada or TopologiaEventos.ReservaCancelada
                or TopologiaEventos.VentaConfirmada ? cambio : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
