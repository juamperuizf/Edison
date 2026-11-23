using System.Configuration;
using System.Globalization;
using Edison.Estadisticas;
using Edison.Network;
using RabbitMQ.Client;

string cadenaConexion;
ConnectionFactory rabbitMq;

try
{
    cadenaConexion = SettingsManager.Read(ConfigKeys.DbConnectionString);
    string puerto = SettingsManager.Read(ConfigKeys.RabbitMqPort);
    if (!int.TryParse(puerto, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numero) ||
        numero is < 1 or > 65535)
    {
        throw new ConfigurationErrorsException("RabbitMqPort debe estar entre 1 y 65535.");
    }

    rabbitMq = new ConnectionFactory
    {
        HostName = SettingsManager.Read(ConfigKeys.RabbitMqHost),
        Port = numero,
        UserName = SettingsManager.Read(ConfigKeys.RabbitMqUser),
        Password = SettingsManager.Read(ConfigKeys.RabbitMqPassword)
    };
}
catch (ConfigurationErrorsException ex)
{
    Console.WriteLine($"Error de configuración, Estadísticas no se inicia: {ex.Message}");
    return;
}

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddSingleton<AvisosModelos>();
builder.Services.AddSingleton(new RepositorioEstadisticas(cadenaConexion));
builder.Services.AddSingleton(rabbitMq);
builder.Services.AddHostedService<ConsumidorEstadisticas>();

WebApplication app = builder.Build();
app.UseExceptionHandler();
app.UseWebSockets();

app.MapGet("/api/estadisticas/modelos/{id}", EndpointsEstadisticas.PorModeloAsync);
app.MapGet("/api/estadisticas/general", EndpointsEstadisticas.GeneralesAsync);
app.MapGet("/ws/estadisticas/modelos/{id:int}", WebSocketEstadisticas.AtenderAsync);

await app.RunAsync();
