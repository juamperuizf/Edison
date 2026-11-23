using System.Text.Json;
using Edison.Network.Eventos;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace Edison.Comprobantes;

internal static class ConsumidorComprobantes
{
    private static readonly JsonSerializerOptions OpcionesJson = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan EsperaReconexion = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan EsperaReintento = TimeSpan.FromSeconds(2);

    // Si RabbitMQ no está disponible se reintenta, para no depender del orden de arranque.
    public static async Task EscucharAsync(
        ConnectionFactory factory, GeneradorComprobantesVenta generador, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await ConsumirAsync(factory, generador, token);
            }
            catch (Exception ex) when (ex is RabbitMQClientException or IOException ||
                                       (ex is OperationCanceledException && !token.IsCancellationRequested))
            {
                Console.Error.WriteLine($"No se pudo conectar con RabbitMQ, se vuelve a intentar: {ex.Message}");
                await Task.Delay(EsperaReconexion, token);
            }
        }
    }

    private static async Task ConsumirAsync(
        ConnectionFactory factory, GeneradorComprobantesVenta generador, CancellationToken token)
    {
        await using IConnection conexion = await factory.CreateConnectionAsync(token);
        await using IChannel canal = await conexion.CreateChannelAsync(cancellationToken: token);

        // Usamos los mismos nombres y opciones que el servidor para poder arrancar en cualquier orden.
        await canal.ExchangeDeclareAsync(TopologiaEventos.Exchange, ExchangeType.Topic,
            durable: true, autoDelete: false, cancellationToken: token);
        await canal.QueueDeclareAsync(TopologiaEventos.ColaComprobantes,
            durable: true, exclusive: false, autoDelete: false, cancellationToken: token);
        await canal.QueueBindAsync(TopologiaEventos.ColaComprobantes, TopologiaEventos.Exchange,
            TopologiaEventos.VentaConfirmada, cancellationToken: token);
        await canal.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: token);

        AsyncEventingBasicConsumer consumidor = new(canal);
        consumidor.ReceivedAsync += (_, entrega) => ProcesarAsync(canal, entrega, generador, token);

        await canal.BasicConsumeAsync(TopologiaEventos.ColaComprobantes, autoAck: false,
            consumer: consumidor, cancellationToken: token);
        Console.WriteLine($"Escuchando la cola {TopologiaEventos.ColaComprobantes}.");
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
    }

    private static async Task ProcesarAsync(
        IChannel canal, BasicDeliverEventArgs entrega, GeneradorComprobantesVenta generador, CancellationToken token)
    {
        try
        {
            // El cuerpo pertenece al cliente de RabbitMQ. Se deserializa antes del primer await.
            Evento<DatosVenta>? evento = LeerEvento(entrega.Body.Span);
            if (entrega.RoutingKey != TopologiaEventos.VentaConfirmada || evento == null)
            {
                Console.Error.WriteLine("Se descartó un mensaje inválido de la cola de comprobantes.");
                await canal.BasicNackAsync(entrega.DeliveryTag, multiple: false, requeue: false,
                    cancellationToken: token);
                return;
            }

            bool generado;
            try
            {
                generado = await generador.GenerarAsync(evento.Datos, evento.FechaUtc, token);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"No se pudo guardar el comprobante de venta #{evento.Datos.IdVenta}: {ex.Message}");
                await Task.Delay(EsperaReintento, token);
                await canal.BasicNackAsync(entrega.DeliveryTag, multiple: false, requeue: true,
                    cancellationToken: token);
                return;
            }

            await canal.BasicAckAsync(entrega.DeliveryTag, multiple: false, cancellationToken: token);
            Console.WriteLine(generado
                ? $"Comprobante generado para venta #{evento.Datos.IdVenta}."
                : $"Ya existe el comprobante de venta #{evento.Datos.IdVenta}.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Al cerrar el canal, RabbitMQ vuelve a dejar disponible la entrega que quedó sin ack.
        }
    }

    private static Evento<DatosVenta>? LeerEvento(ReadOnlySpan<byte> cuerpo)
    {
        try
        {
            Evento<DatosVenta>? evento = JsonSerializer.Deserialize<Evento<DatosVenta>>(cuerpo, OpcionesJson);
            if (evento?.Tipo != TopologiaEventos.VentaConfirmada || evento.IdEvento == Guid.Empty ||
                evento.FechaUtc == default || evento.Datos == null)
            {
                return null;
            }

            DatosVenta venta = evento.Datos;
            if (venta.IdVenta <= 0 || venta.IdPago <= 0 || venta.IdReserva <= 0 || venta.IdModelo <= 0 ||
                venta.Importe <= 0 || string.IsNullOrWhiteSpace(venta.NombreModelo) ||
                string.IsNullOrWhiteSpace(venta.Comprador))
            {
                return null;
            }

            return evento;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
