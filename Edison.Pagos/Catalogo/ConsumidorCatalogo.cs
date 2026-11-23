using System.Configuration;
using System.Globalization;
using System.Text.Json;
using Edison.Network;
using Edison.Network.Eventos;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace Edison.Pagos.Catalogo;

internal sealed class ConsumidorCatalogo(
    ConnectionFactory factory, CambiosCatalogo cambios, ILogger<ConsumidorCatalogo> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions OpcionesJson = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan EsperaReconexion = TimeSpan.FromSeconds(5);

    public static ConnectionFactory LeerConexion()
    {
        string puerto = SettingsManager.Read(ConfigKeys.RabbitMqPort);
        if (!int.TryParse(puerto, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numero) ||
            numero is < 1 or > 65535)
        {
            throw new ConfigurationErrorsException("RabbitMqPort debe estar entre 1 y 65535.");
        }

        return new ConnectionFactory
        {
            HostName = SettingsManager.Read(ConfigKeys.RabbitMqHost),
            Port = numero,
            UserName = SettingsManager.Read(ConfigKeys.RabbitMqUser),
            Password = SettingsManager.Read(ConfigKeys.RabbitMqPassword)
        };
    }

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
        await canal.QueueDeclareAsync(TopologiaEventos.ColaCatalogo, durable: true, exclusive: false,
            autoDelete: false, cancellationToken: token);
        foreach (string clave in new[] { "modelo.*", TopologiaEventos.ReservaConfirmada, TopologiaEventos.ReservaCancelada })
        {
            await canal.QueueBindAsync(TopologiaEventos.ColaCatalogo, TopologiaEventos.Exchange, clave,
                cancellationToken: token);
        }

        AsyncEventingBasicConsumer consumidor = new(canal);
        consumidor.ReceivedAsync += (_, entrega) => ProcesarAsync(canal, entrega, token);
        await canal.BasicConsumeAsync(TopologiaEventos.ColaCatalogo, autoAck: false,
            consumer: consumidor, cancellationToken: token);
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
    }

    private async Task ProcesarAsync(IChannel canal, BasicDeliverEventArgs entrega, CancellationToken token)
    {
        Evento<DatosModelo>? evento = null;
        try
        {
            // Las reservas también incluyen idModelo. El resto de sus datos no hace falta para refrescar.
            evento = JsonSerializer.Deserialize<Evento<DatosModelo>>(entrega.Body.Span, OpcionesJson);
        }
        catch (JsonException)
        {
            // Un mensaje inválido no se puede procesar aunque se vuelva a encolar.
        }

        if (evento?.Datos is not { IdModelo: > 0 } || evento.Tipo != entrega.RoutingKey)
        {
            logger.LogWarning("Se descartó un aviso inválido de la cola de catálogo.");
            await canal.BasicNackAsync(entrega.DeliveryTag, multiple: false, requeue: false, cancellationToken: token);
            return;
        }

        cambios.Avisar();
        await canal.BasicAckAsync(entrega.DeliveryTag, multiple: false, cancellationToken: token);
    }
}
