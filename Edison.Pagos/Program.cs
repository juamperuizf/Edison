using System.Configuration;
using System.Text.Json.Serialization;
using Edison.Grpc;
using Edison.Pagos;
using Edison.Pagos.Catalogo;
using Edison.Pagos.Datos;
using Edison.Pagos.Dtos;
using Edison.Pagos.Servicios;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using MySqlConnector;
using RabbitMQ.Client;

// Servidor de gestión de pagos de EDISON: API REST para el cliente web. Hacia el servidor
// principal habla por gRPC (consultas y órdenes que necesita resolver en el momento).

// La configuración se lee completa antes de levantar nada: si falta una variable o un valor no
// sirve, se avisa qué corregir y el proceso termina, igual que en el servidor principal.
Configuracion configuracion;
RepositorioPagos repositorio;
ConnectionFactory rabbitMq;

try
{
    configuracion = Configuracion.Leer();
    rabbitMq = ConsumidorCatalogo.LeerConexion();
    repositorio = new RepositorioPagos(configuracion);
    await repositorio.VerificarConexionAsync();
}
catch (ConfigurationErrorsException ex)
{
    Console.WriteLine($"Error de configuración, el servidor de pagos no se inicia: {ex.Message}");
    return;
}
catch (MySqlException ex)
{
    Console.WriteLine($"No se pudo acceder a la base de datos de pagos: {ex.Message}");
    return;
}

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Solo advertencias y errores del framework: la consola queda para los mensajes propios.
builder.Logging.SetMinimumLevel(LogLevel.Warning);

// ASP.NET avisa que sus claves de "data protection" no se guardan fuera del contenedor. Esas
// claves son para cookies y formularios, que este servidor no usa: el aviso no aplica.
builder.Logging.AddFilter("Microsoft.AspNetCore.DataProtection", LogLevel.Error);

builder.WebHost.ConfigureKestrel(opciones => opciones.ListenAnyIP(configuracion.Puerto));

ServicioTokens tokens = new ServicioTokens(configuracion);

builder.Services.AddSingleton(configuracion);
builder.Services.AddSingleton(repositorio);
builder.Services.AddSingleton(tokens);
builder.Services.AddSingleton<NotificadorPagos>();
builder.Services.AddScoped<ClienteEdison>();
builder.Services.AddScoped<ServicioPagos>();
builder.Services.AddSingleton(rabbitMq);
builder.Services.AddSingleton<CambiosCatalogo>();
builder.Services.AddHostedService<ConsumidorCatalogo>();

// Cliente gRPC generado a partir de Protos/edison.proto. La fábrica reutiliza la misma conexión
// HTTP/2 para todas las llamadas.
builder.Services.AddGrpcClient<ServicioEdison.ServicioEdisonClient>(opciones =>
{
    opciones.Address = configuracion.UrlGrpcServidorPrincipal;
});

// HttpClient para llamar al webhook del servidor principal. La fábrica administra las conexiones.
builder.Services.AddHttpClient(NotificadorPagos.NOMBRE_CLIENTE_HTTP, cliente =>
{
    cliente.Timeout = TimeSpan.FromSeconds(5);
});

// Tarea en segundo plano que reintenta las notificaciones que no salieron (SGP4).
builder.Services.AddHostedService<ReintentoNotificaciones>();

builder.Services
    .AddControllers()
    .AddJsonOptions(opciones =>
    {
        // Los estados viajan como texto ("Acreditado"). Un número se rechaza con 400.
        opciones.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    })
    .ConfigureApiBehaviorOptions(opciones =>
    {
        // Un cuerpo JSON mal formado responde con el mismo formato que el resto de los errores.
        opciones.InvalidModelStateResponseFactory = _ =>
            new BadRequestObjectResult(new ErrorDto("Datos inválidos en el pedido."));
    });

// Autenticación stateless (CWP1): cada request trae su token en el header
// "Authorization: Bearer <token>". Se valida firma, emisor, destinatario y vencimiento; no se
// consulta ninguna sesión guardada.
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(opciones =>
    {
        // Sin esto, la librería renombra los claims a los nombres largos de .NET.
        opciones.MapInboundClaims = false;

        opciones.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = ServicioTokens.EMISOR,
            ValidateAudience = true,
            ValidAudience = ServicioTokens.EMISOR,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = tokens.Clave,
            NameClaimType = ServicioTokens.CLAIM_USUARIO,
            // Por defecto se toleran 5 minutos de diferencia de reloj; acá el que emite y el que
            // valida son el mismo proceso, así que el vencimiento es exacto.
            ClockSkew = TimeSpan.Zero
        };

        // Por defecto un 401 sale sin cuerpo. Se le pone el mismo formato que al resto de los errores.
        opciones.Events = new JwtBearerEvents
        {
            OnMessageReceived = contexto =>
            {
                if (contexto.Request.Path == WebSocketCatalogo.Ruta &&
                    !contexto.Request.Headers.ContainsKey("Authorization"))
                {
                    contexto.Token = contexto.Request.Cookies[WebSocketCatalogo.CookieJwt];
                }
                return Task.CompletedTask;
            },
            OnChallenge = async contexto =>
            {
                contexto.HandleResponse();
                contexto.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await contexto.Response.WriteAsJsonAsync(
                    new ErrorDto("Debe iniciar sesión: falta el token o no es válido."));
            }
        };
    });

builder.Services.AddAuthorization();

WebApplication app = builder.Build();

// Si el servidor principal no responde por gRPC, el pedido no se puede resolver: 503 con el mismo
// formato de error, en vez de un 500 genérico.
app.Use(async (contexto, siguiente) =>
{
    try
    {
        await siguiente(contexto);
    }
    catch (ServidorPrincipalNoDisponibleException ex)
    {
        Console.WriteLine($"Servidor principal no disponible: {ex.InnerException?.Message}");
        contexto.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await contexto.Response.WriteAsJsonAsync(new ErrorDto(ex.Message));
    }
});

app.UseAuthentication();
app.UseAuthorization();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseWebSockets();

app.MapControllers();
app.MapGet(WebSocketCatalogo.Ruta, WebSocketCatalogo.AtenderAsync).RequireAuthorization();
app.MapGet("/salud", () => Results.Ok(new { estado = "ok" }));

Console.WriteLine($"Servidor de pagos escuchando en puerto: {configuracion.Puerto}");
Console.WriteLine(configuracion.NotificacionesActivas
    ? $"Notificaciones de pago activas hacia {configuracion.UrlWebhook}"
    : "Notificaciones de pago DESACTIVADAS: los pagos acreditados quedan sin notificar.");

await app.RunAsync();
