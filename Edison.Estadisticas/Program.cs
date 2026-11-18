using System.Globalization;
using Edison.Estadisticas;
using Edison.Network;
using RabbitMQ.Client;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddSingleton<AvisosModelos>();
builder.Services.AddSingleton(new RepositorioEstadisticas(SettingsManager.Read(ConfigKeys.DbConnectionString)));
builder.Services.AddSingleton(new ConnectionFactory
{
    HostName = SettingsManager.Read(ConfigKeys.RabbitMqHost),
    Port = int.Parse(SettingsManager.Read(ConfigKeys.RabbitMqPort), CultureInfo.InvariantCulture),
    UserName = SettingsManager.Read(ConfigKeys.RabbitMqUser),
    Password = SettingsManager.Read(ConfigKeys.RabbitMqPassword)
});
builder.Services.AddHostedService<ConsumidorEstadisticas>();

WebApplication app = builder.Build();
app.UseExceptionHandler();
app.UseWebSockets();

app.MapGet("/api/estadisticas/modelos/{id}", EndpointsEstadisticas.PorModeloAsync);
app.MapGet("/api/estadisticas/general", EndpointsEstadisticas.GeneralesAsync);
app.MapGet("/ws/estadisticas/modelos/{id:int}", WebSocketEstadisticas.AtenderAsync);

await app.RunAsync();
