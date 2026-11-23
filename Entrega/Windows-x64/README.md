# Compilados Release para Windows x64

Seis aplicaciones publicadas con `dotnet publish -c Release -r win-x64 --self-contained false`, una por carpeta.

## Requisitos

- .NET 10 Runtime para todas.
- ASP.NET Core 10 Runtime para `Edison.Server`, `Edison.Pagos` y `Edison.Estadisticas`.
- MySQL y RabbitMQ en marcha. La forma más simple es levantarlos con Compose desde la raíz del repositorio,
  que además crea los esquemas `edison` y `edison_pagos`. Compose pide el `.env` completo, también para estos dos
  servicios (ver "Antes de empezar" en `DOCKER.md`):

```powershell
docker compose up -d --wait db rabbitmq
```

Con los valores de `.env.example`, MySQL queda en `127.0.0.1:3307` y RabbitMQ en `127.0.0.1:5672` (usuario `edison`).

## Configuración

Las aplicaciones no usan archivos de configuración: leen todo de variables de entorno, igual que en Docker
(`compose.yaml` tiene los mismos nombres). Si falta una variable obligatoria, la aplicación lo indica al iniciar.
Ejecutar cada `.exe` desde su propia carpeta (Pagos sirve la página web desde `wwwroot`).

| Aplicación | Variables obligatorias | Opcionales (valor por defecto) |
|---|---|---|
| Edison.Server | `ServerIp`, `ServerPort`, `GrpcPort`, `HttpPort`, `TiempoReservaSegundos`, `ImagesPath`, `ComprobantesPath`, `DbConnectionString`, `RabbitMqHost`, `RabbitMqPort`, `RabbitMqUser`, `RabbitMqPassword`, `WebhookPagosToken` | — |
| Edison.Pagos | `HttpPort`, `EdisonGrpcUrl`, `JwtClave` (32 caracteres o más), `WebhookPagosUrl`, `WebhookPagosToken`, `DbConnectionString`, `RabbitMqHost`, `RabbitMqPort`, `RabbitMqUser`, `RabbitMqPassword` | `JwtMinutos` (60), `NotificacionesPagoActivas` (true), `ReintentoNotificacionSegundos` (15), `PorcentajeAcreditacion` (80) |
| Edison.Estadisticas | `DbConnectionString` (esquema `edison`), `RabbitMqHost`, `RabbitMqPort`, `RabbitMqUser`, `RabbitMqPassword` | `ASPNETCORE_URLS`: sin ella escucha en `http://localhost:5000` y Admin no conecta con su valor por defecto |
| Edison.Comprobantes | `ComprobantesPath`, `RabbitMqHost`, `RabbitMqPort`, `RabbitMqUser`, `RabbitMqPassword` | — |
| Edison.Admin | — | `EstadisticasUrl` (`http://127.0.0.1:8081`) |
| Edison.Client | `LocalIp`, `ServerIp`, `ServerPort` | `LocalPort` (0) |

Las rutas relativas de `ImagesPath` y `ComprobantesPath` se resuelven desde la carpeta del ejecutable.

Server, Pagos, Estadisticas y Comprobantes necesitan MySQL o RabbitMQ según sus variables. Server no inicia sin
RabbitMQ; los otros tres reintentan la conexión hasta que esté disponible.

## Ejemplo en PowerShell

Valores de ejemplo para una sola PC. Reemplazar las contraseñas y el token por los del `.env`. Cada bloque va en una
terminal distinta, abierta en la carpeta de esa aplicación.

```powershell
# Comunes a Server, Pagos, Estadisticas y Comprobantes
$env:RabbitMqHost = "127.0.0.1"; $env:RabbitMqPort = "5672"
$env:RabbitMqUser = "edison";    $env:RabbitMqPassword = "<RABBITMQ_PASSWORD>"
```

```powershell
# Edison.Server
$env:ServerIp = "127.0.0.1"; $env:ServerPort = "8000"; $env:GrpcPort = "8001"; $env:HttpPort = "8002"
$env:TiempoReservaSegundos = "10"; $env:ImagesPath = "Imagenes"; $env:ComprobantesPath = "Comprobantes"
$env:DbConnectionString = "Server=127.0.0.1;Port=3307;Database=edison;User ID=edison;Password=<DB_PASSWORD>"
$env:WebhookPagosToken = "<WEBHOOK_TOKEN>"
.\Edison.Server.exe
```

```powershell
# Edison.Pagos (web en http://localhost:8100)
$env:HttpPort = "8100"; $env:EdisonGrpcUrl = "http://127.0.0.1:8001"
$env:JwtClave = "<JWT_CLAVE de 32 caracteres o más>"
$env:WebhookPagosUrl = "http://127.0.0.1:8002/webhooks/pagos"; $env:WebhookPagosToken = "<WEBHOOK_TOKEN>"
$env:DbConnectionString = "Server=127.0.0.1;Port=3307;Database=edison_pagos;User ID=edison;Password=<DB_PASSWORD>"
.\Edison.Pagos.exe
```

```powershell
# Edison.Estadisticas (para abrir Admin desde otra PC, escuchar en http://0.0.0.0:8081)
$env:ASPNETCORE_URLS = "http://127.0.0.1:8081"
$env:DbConnectionString = "Server=127.0.0.1;Port=3307;Database=edison;User ID=edison;Password=<DB_PASSWORD>"
.\Edison.Estadisticas.exe
```

```powershell
# Edison.Comprobantes (se pueden abrir varias instancias para repartir el trabajo)
$env:ComprobantesPath = "ComprobantesVenta"
.\Edison.Comprobantes.exe
```

```powershell
# Edison.Client y Edison.Admin
$env:LocalIp = "127.0.0.1"; $env:ServerIp = "127.0.0.1"; $env:ServerPort = "8000"
.\Edison.Client.exe
.\Edison.Admin.exe
```
