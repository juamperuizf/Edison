using System.Text.Json;
using Edison.Network;
using Edison.Network.Eventos;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Edison.Server;

public sealed class PublicadorEventos : IAsyncDisposable
{
    private static readonly JsonSerializerOptions OpcionesJson = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan LimiteEspera = TimeSpan.FromSeconds(5);

    private readonly IConnection _conexion;
    private readonly IChannel _canal;

    // Los clientes y las tareas de reservas comparten el mismo canal de publicación.
    private readonly SemaphoreSlim _turnoPublicacion = new(1, 1);

    private PublicadorEventos(IConnection conexion, IChannel canal)
    {
        _conexion = conexion;
        _canal = canal;
    }

    public static async Task<PublicadorEventos> ConectarAsync(int puerto)
    {
        ConnectionFactory factory = new ConnectionFactory
        {
            HostName = SettingsManager.Read(ConfigKeys.RabbitMqHost),
            Port = puerto,
            UserName = SettingsManager.Read(ConfigKeys.RabbitMqUser),
            Password = SettingsManager.Read(ConfigKeys.RabbitMqPassword)
        };

        using CancellationTokenSource espera = new(LimiteEspera);
        CancellationToken token = espera.Token;
        IConnection conexion = await factory.CreateConnectionAsync(token);

        try
        {
            CreateChannelOptions opciones = new(
                publisherConfirmationsEnabled: true,
                publisherConfirmationTrackingEnabled: true);
            IChannel canal = await conexion.CreateChannelAsync(opciones, token);

            await canal.ExchangeDeclareAsync(TopologiaEventos.Exchange, ExchangeType.Topic,
                durable: true, autoDelete: false, cancellationToken: token);
            await DeclararColaAsync(canal, TopologiaEventos.ColaEstadisticas, token,
                TopologiaEventos.ReservaConfirmada, TopologiaEventos.ReservaCancelada, TopologiaEventos.VentaConfirmada);
            await DeclararColaAsync(canal, TopologiaEventos.ColaComprobantes, token,
                TopologiaEventos.VentaConfirmada);
            await DeclararColaAsync(canal, TopologiaEventos.ColaCatalogo, token,
                TopologiaEventos.ReservaConfirmada, TopologiaEventos.ReservaCancelada, "modelo.*");

            return new PublicadorEventos(conexion, canal);
        }
        catch
        {
            await conexion.DisposeAsync();
            throw;
        }
    }

    private static async Task DeclararColaAsync(
        IChannel canal, string cola, CancellationToken token, params string[] claves)
    {
        await canal.QueueDeclareAsync(cola, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: token);

        foreach (string clave in claves)
        {
            await canal.QueueBindAsync(cola, TopologiaEventos.Exchange, clave, cancellationToken: token);
        }
    }

    public Task<bool> PublicarVentaAsync(DatosVenta datos, DateTimeOffset fechaPago)
    {
        return PublicarAsync(TopologiaEventos.VentaConfirmada, datos, fechaPago);
    }

    // Devuelve false si RabbitMQ no confirmó el mensaje. El que llama decide si puede reintentar.
    internal async Task<bool> PublicarAsync<T>(string tipo, T datos, DateTimeOffset fecha)
    {
        Evento<T> evento = new(Guid.NewGuid(), tipo, fecha.ToUniversalTime(), datos);
        byte[] cuerpo = JsonSerializer.SerializeToUtf8Bytes(evento, OpcionesJson);
        BasicProperties propiedades = new BasicProperties
        {
            MessageId = evento.IdEvento.ToString(),
            ContentType = "application/json",
            Persistent = true
        };

        using CancellationTokenSource espera = new(LimiteEspera);
        CancellationToken token = espera.Token;

        try
        {
            await _turnoPublicacion.WaitAsync(token);
            try
            {
                await _canal.BasicPublishAsync(TopologiaEventos.Exchange, tipo,
                    mandatory: true, basicProperties: propiedades, body: cuerpo, cancellationToken: token);
            }
            finally
            {
                _turnoPublicacion.Release();
            }

            return true;
        }
        catch (Exception ex) when (ex is RabbitMQClientException or IOException or OperationCanceledException)
        {
            // La operación de negocio ya se guardó en MySQL.
            Console.WriteLine($"Sin confirmación de RabbitMQ para {tipo} ({evento.IdEvento}): {ex.Message}");
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _canal.DisposeAsync();
        }
        finally
        {
            _turnoPublicacion.Dispose();
            await _conexion.DisposeAsync();
        }
    }
}
