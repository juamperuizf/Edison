using System.Configuration;
using System.Text.Json.Serialization;
using Edison.Grpc;
using Edison.Pagos;
using Edison.Pagos.Datos;
using Edison.Pagos.Dtos;
using Edison.Pagos.Servicios;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using MySqlConnector;

// Servidor de gestión de pagos de EDISON: API REST para el cliente web. Hacia el servidor
// principal habla por gRPC (consultas y órdenes que necesita resolver en el momento).

// La configuración se lee completa antes de levantar nada: si falta una variable o un valor no
// sirve, se avisa qué corregir y el proceso termina, igual que en el servidor principal.
Configuracion configuracion;
RepositorioPagos repositorio;

try
{
    configuracion = Configuracion.Leer();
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

builder.WebHost.ConfigureKestrel(opciones => opciones.ListenAnyIP(configuracion.Puerto));

ServicioTokens tokens = new ServicioTokens(configuracion);

builder.Services.AddSingleton(configuracion);
builder.Services.AddSingleton(repositorio);
builder.Services.AddSingleton(tokens);
builder.Services.AddScoped<ClienteEdison>();
builder.Services.AddScoped<ServicioPagos>();

// Cliente gRPC generado a partir de Protos/edison.proto. La fábrica reutiliza la misma conexión
// HTTP/2 para todas las llamadas.
builder.Services.AddGrpcClient<ServicioEdison.ServicioEdisonClient>(opciones =>
{
    opciones.Address = configuracion.UrlGrpcServidorPrincipal;
});

builder.Services
    .AddControllers()
    .AddJsonOptions(opciones =>
    {
        // Los estados viajan como texto ("Acreditado") y no como número.
        opciones.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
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

app.MapControllers();
app.MapGet("/salud", () => Results.Ok(new { estado = "ok" }));

Console.WriteLine($"Servidor de pagos escuchando en puerto: {configuracion.Puerto}");

await app.RunAsync();
