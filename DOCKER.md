# Ejecutar EDISON con Docker

Los Dockerfiles construyen las aplicaciones para Linux con .NET 10. El servidor principal y el servidor de pagos usan multi-stage build; el cliente de consola sigue con una sola etapa. No se reutilizan los ejecutables Windows.

## Antes de empezar

1. Instalar y abrir Docker Desktop.
2. Esperar a que indique **Engine running**. Docker Desktop debe usar **Linux containers**.
3. Copiar `.env.example` a `.env` y definir `DB_ROOT_PASSWORD`, `DB_PASSWORD`, `RABBITMQ_PASSWORD`, `JWT_CLAVE` (al menos 32 caracteres) y `WEBHOOK_TOKEN`. Compose no arranca ningún servicio si falta alguna. Si ya existe un `.env` del Obligatorio 2, conservar las contraseñas de MySQL y agregar las otras tres. Git ignora `.env`.
4. Abrir PowerShell en la raíz del repositorio y comprobar:

   ```powershell
   docker info --format '{{.OSType}}'
   docker compose version
   ```

   El primer comando debe imprimir `linux`. Si falla, el motor todavía no está listo. No hace falta modificar código ni hacer `dotnet publish` en Windows.

## Construir y ejecutar

Desde la raíz del repositorio:

```powershell
docker compose --profile cliente build
docker compose up -d servidor comprobantes estadisticas
docker compose ps
docker compose logs db rabbitmq servidor comprobantes estadisticas
docker compose --profile cliente run --rm cliente
```

- `--profile cliente build` construye las imágenes de las aplicaciones. Descarga la imagen SDK de .NET 10 si falta.
- `up -d servidor comprobantes estadisticas` inicia MySQL y RabbitMQ, espera a que estén listos y arranca las aplicaciones. Publica el puerto 8000 de la PC para el cliente TCP.
- `ps` muestra si los servicios ya están listos. El servidor registra `Escuchando en puerto: 8000` y el servicio de comprobantes registra `Escuchando la cola comprobantes.`.
- `--profile cliente run --rm cliente` crea un cliente interactivo y lo elimina al salir. Se puede abrir otra ventana de PowerShell y ejecutar el mismo comando para un segundo cliente. Cuando pregunte la IP o nombre del servidor, presionar Enter: dentro de Compose, `servidor` se resuelve por la red de Docker.

Para terminar, salir de los clientes con la opción del menú y ejecutar:

```powershell
docker compose --profile cliente down
```

`down` detiene y quita contenedores y red. Conserva las carpetas de `data/`, el volumen `mysql_data` y el volumen `rabbitmq_data` con las colas y mensajes de RabbitMQ. La opción `-v` elimina esos volúmenes.

Si se cambia el código, ejecutar otra vez `docker compose --profile cliente build` y `docker compose up -d servidor comprobantes estadisticas` antes de probarlo. Si el puerto 8000 de la PC está ocupado, cambiar `HOST_SERVER_PORT` en `.env` (por ejemplo a `8001`) y volver a iniciar. El puerto interno sigue siendo 8000.

El esquema inicial está en `db/init.sql`. La imagen oficial de MySQL lo ejecuta **solo cuando `mysql_data` está vacío**. Cambiar ese archivo después no actualiza automáticamente una base ya creada; los cambios futuros requieren una migración explícita. Cambiar las contraseñas en `.env` tampoco altera las credenciales de una base ya inicializada.

## Archivos visibles desde Windows

Compose monta carpetas del repositorio en los contenedores:

| Carpeta en la PC | Ruta en el contenedor | Uso |
| --- | --- | --- |
| `data/imagenes` | `/data/imagenes` del servidor | Imágenes guardadas de los modelos |
| `data/comprobantes` | `/data/comprobantes` del servidor | Comprobantes: un `comprobante-reserva-N.txt` por cada reserva confirmada |
| `data/comprobantes-venta` | `/data/comprobantes-venta` de Comprobantes | Un `comprobante-venta-N.txt` por venta, donde `N` es el ID de venta |
| `data/subidas` | `/data/subidas` del cliente | Archivos que el cliente puede subir |
| `data/descargas` | `/data/descargas` del cliente | Imágenes descargadas por el cliente |

Los datos internos de MySQL están en el volumen Docker `mysql_data`, no en `data/`. Para verlos se consulta la base; no se editan directamente sus archivos.

Para subir una imagen, colocar el JPG o PNG en `data/subidas` de Windows y, cuando el cliente pida la ruta, escribir `/data/subidas/nombre.jpg`. Una ruta como `C:\Users\...` no existe dentro del contenedor Linux. Para descargar, al preguntar la carpeta destino, presionar Enter: la carpeta actual del cliente es `/data/descargas`, que corresponde a `data/descargas` en Windows.

Las imágenes ya no se borran automáticamente al iniciar o apagar el servidor. Los modelos y el nombre de su imagen permanecen en MySQL, y el archivo permanece en `data/imagenes`. Borrar o reemplazar un modelo sigue intentando borrar únicamente la imagen correspondiente.

## Variables de entorno

`SettingsManager` lee variables de entorno con el mismo nombre de cada clave. En Linux las mayúsculas y minúsculas importan. Una variable obligatoria ausente provoca un error que nombra la clave y no inicia ese programa. Compose provee los valores de esta tabla. Un archivo `.env` por sí solo no configura una ejecución directa con `dotnet run`: Compose lo procesa cuando se usa Compose.

| Variable | Programa | Valor de Compose | Uso |
| --- | --- | --- | --- |
| `ServerIp` | servidor | `0.0.0.0` | Escuchar en todas las interfaces del contenedor |
| `ServerPort` | ambos | `8000` | Puerto TCP interno |
| `TiempoReservaSegundos` | servidor | `10` | Tiempo para resolver reservas pendientes |
| `ImagesPath` | servidor | `/data/imagenes` | Ruta de imágenes; también admite ruta relativa al ejecutable |
| `ComprobantesPath` | servidor | `/data/comprobantes` | Ruta de comprobantes de reservas confirmadas; también admite ruta relativa al ejecutable |
| `DbConnectionString` | servidor | conexión al servicio `db` | Cadena de conexión MySQL; Compose usa `DB_PASSWORD` de `.env` |
| `GrpcPort` | servidor | `8001` | Puerto gRPC (HTTP/2) para los otros servicios de EDISON. No se publica en la PC |
| `HttpPort` | servidor | `8002` | Puerto HTTP/1.1 del servidor principal. Se publica solo en `127.0.0.1` |
| `RabbitMqHost`, `RabbitMqPort` | servidor | `rabbitmq`, `5672` | Dirección AMQP del broker dentro de Compose |
| `RabbitMqUser`, `RabbitMqPassword` | servidor | `edison`, `RABBITMQ_PASSWORD` de `.env` | Credenciales del broker |
| `LocalIp`, `LocalPort` | cliente actual | `0.0.0.0`, `0` | Interfaz local y puerto efímero |
| `ServerIp` | cliente | `servidor` | Nombre de servicio que resuelve Docker; también acepta una IPv4 manual |

El servidor principal escucha en tres puertos: `ServerPort` para el protocolo TCP propio del cliente de consola, `GrpcPort` para gRPC y `HttpPort` para HTTP. Tienen que ser distintos: gRPC usa HTTP/2 y, sin TLS, no puede compartir puerto con HTTP/1.1. Para comprobar que el host web levantó: `curl http://127.0.0.1:8002/salud`.

MySQL publica el puerto `3306` del contenedor únicamente en `127.0.0.1:3307` de la PC (o `HOST_DB_PORT` si se cambia en `.env`). No queda expuesto a otras máquinas de la red. No se ponen contraseñas reales en el repositorio ni en los Dockerfiles.

Para ejecutar el servidor fuera de Docker, levantar MySQL y RabbitMQ con `docker compose up -d db rabbitmq` y definir las variables en la terminal antes de `dotnet run`. Reemplazar los valores del ejemplo por `DB_PASSWORD`, `RABBITMQ_PASSWORD` y `WEBHOOK_TOKEN` del `.env` y usar los puertos publicados en la PC.

```powershell
$env:ServerIp = '0.0.0.0'
$env:ServerPort = '8000'
$env:TiempoReservaSegundos = '10'
$env:ImagesPath = 'Imagenes'
$env:ComprobantesPath = 'Comprobantes'
$env:GrpcPort = '8001'
$env:HttpPort = '8002'
$env:DbConnectionString = 'Server=127.0.0.1;Port=3307;Database=edison;User ID=edison;Password=TU_CLAVE'
$env:RabbitMqHost = '127.0.0.1'
$env:RabbitMqPort = '5672'
$env:RabbitMqUser = 'edison'
$env:RabbitMqPassword = 'TU_CLAVE_RABBITMQ'
$env:WebhookPagosToken = 'TU_TOKEN'
dotnet run --project Edison.Server
```

Ejemplo de cliente en otra terminal:

```powershell
$env:LocalIp = '0.0.0.0'
$env:LocalPort = '0'
$env:ServerIp = '127.0.0.1'
$env:ServerPort = '8000'
dotnet run --project Edison.Client
```

Si cliente y servidor están en computadoras distintas, la IP manual debe ser la IPv4 alcanzable de la computadora que ejecuta el servidor y el firewall debe permitir el puerto publicado. La IP `0.0.0.0` del mensaje del servidor significa «escuchar en todas las interfaces»; no se ingresa como destino en el cliente.

## Eventos en RabbitMQ

La consola de administración está en `http://localhost:15672`. Ingresar con el usuario `edison` y `RABBITMQ_PASSWORD` del `.env`. `HOST_RABBITMQ_UI_PORT` y `HOST_RABBITMQ_PORT` cambian los puertos publicados en la PC. RabbitMQ usa la contraseña inicial al crear su volumen. Si el volumen ya existe y se cambia la contraseña, también hay que actualizar el usuario en RabbitMQ.

El servidor declara el exchange `edison.eventos` de tipo `topic` y sus colas al arrancar.

| Cola | Claves de enrutamiento |
| --- | --- |
| `estadisticas` | `reserva.confirmada`, `reserva.cancelada`, `venta.confirmada` |
| `comprobantes` | `venta.confirmada` |
| `catalogo` | `modelo.*`, `reserva.confirmada`, `reserva.cancelada` |

Cada evento lleva `idEvento`, `tipo`, `fechaUtc` y `datos` en JSON. Las reservas llevan sus dos identificadores (`idReserva` e `idModelo`). Las altas, modificaciones y bajas llevan `idModelo`. El catálogo puede usar el aviso para volver a consultar los valores vigentes, incluso cuando se publica una cancelación de una reserva que todavía estaba pendiente.

Después de registrar una venta, el webhook llama a `PublicadorEventos.PublicarVentaAsync(datos, fechaPago)` para publicar su identificador, pago, reserva, modelo, comprador e importe. Si RabbitMQ no confirma, responde 503 y el servidor de pagos vuelve a notificar; al reintentar, el evento se publica aunque la venta ya estuviera registrada.

Para verificar el enrutamiento con los consumidores apagados, registrar un modelo desde el cliente, confirmar una reserva y cancelarla. En **Queues and Streams** deberían quedar un alta y dos eventos de reserva en `catalogo`, solo los dos eventos de reserva en `estadisticas` y ningún mensaje nuevo en `comprobantes`. Se pueden ver desde **Get messages** con la opción de volver a poner los mensajes en la cola.

El servidor espera confirmación de RabbitMQ después de guardar el cambio en MySQL. Las colas durables y los mensajes persistentes permiten que un consumidor los lea cuando vuelva a arrancar. Si falla la publicación, el servidor registra el error y conserva el cambio en MySQL. Una interrupción entre guardar y publicar puede dejar ese cambio sin evento.

## Comprobantes de venta en paralelo

`Edison.Comprobantes` consume `venta.confirmada` y genera un archivo de texto con el vehículo, el comprador, el importe y la fecha de pago en UTC. Todas las instancias consumen de la cola `comprobantes` y comparten la carpeta del host. En Docker se puede cambiar manualmente la cantidad de instancias:

```powershell
docker compose up -d --build --scale comprobantes=2 comprobantes
docker compose ps comprobantes
docker compose logs comprobantes
```

En un entorno de prueba, publicar varios eventos `venta.confirmada` sobre `edison.eventos` desde la interfaz de RabbitMQ. Usar la misma clave de enrutamiento y un `idVenta` distinto para cada venta. Ejemplo de cuerpo:

```json
{
  "idEvento": "b557188b-d19a-4a45-b30f-01906cbeb400",
  "tipo": "venta.confirmada",
  "fechaUtc": "2026-11-18T14:30:00Z",
  "datos": {
    "idVenta": 12,
    "idPago": 20,
    "idReserva": 34,
    "idModelo": 5,
    "nombreModelo": "Modelo de prueba",
    "comprador": "comprador-prueba",
    "importe": 23000.50
  }
}
```

Los logs muestran qué instancia generó cada archivo. Reenviar una venta con el mismo `idVenta` conserva el archivo existente. Si escribir falla, la instancia espera dos segundos y devuelve el mensaje a la cola para reintentar. Un mensaje con JSON o datos inválidos se registra y se descarta. Los archivos completos quedan en `data/comprobantes-venta`. Se pueden quitar archivos `.part` que hayan quedado tras un cierre forzado cuando estén detenidas todas las instancias de Comprobantes.

Para ejecutar Comprobantes fuera de Docker, usar las variables `RabbitMqHost`, `RabbitMqPort`, `RabbitMqUser` y `RabbitMqPassword` del ejemplo anterior y definir `ComprobantesPath` con una carpeta para comprobantes de venta. Ejecutar `dotnet run --project Edison.Comprobantes`.

## Consultar estadísticas comerciales

```powershell
docker compose up -d --build estadisticas
Invoke-RestMethod 'http://localhost:8081/api/estadisticas/modelos/1'
Invoke-RestMethod 'http://localhost:8081/api/estadisticas/general'
Invoke-RestMethod 'http://localhost:8081/api/estadisticas/general?desde=2026-11-01&hasta=2026-11-30&top=3'
```

El puerto local por defecto es 8081. Se cambia con `HOST_ESTADISTICAS_PORT` en `.env`. Dentro de Compose la dirección es `http://estadisticas:8080`. Reemplazar `1` por el ID de un modelo existente.

- La consulta por modelo devuelve las reservas que están en estado `Confirmada`, las ventas acreditadas y su importe total. Si el modelo no existe devuelve HTTP 404. Si existe y todavía no tuvo actividad, las cantidades e importes son cero.
- La consulta general devuelve la cantidad de ventas acreditadas, el total facturado y el ranking por cantidad vendida. En un empate se ordena por ID de modelo.
- `desde` y `hasta` son opcionales y filtran por fecha de pago UTC con formato `yyyy-MM-dd`. Ambos días se incluyen. `top` es opcional y limita las filas del ranking. Los totales corresponden a todas las ventas del período.
- Importar la colección `Documentacion/Postman/EDISON-Estadisticas.postman_collection.json` para probar estas consultas. Se pueden cambiar `estadisticasUrl`, `idModelo`, `desde` y `hasta` en las variables de colección.

Los totales se consultan en MySQL. El consumidor de RabbitMQ recibe los avisos de reservas y ventas y señala a las conexiones WebSocket que siguen ese modelo.

## Cliente administrativo

```powershell
docker compose up -d --build servidor estadisticas
docker compose --profile admin run --build --rm admin
```

- **Estadísticas en vivo.** Ingresar el ID de un modelo existente. La consola muestra sus cifras actuales y las actualiza cuando se confirma, cancela o vende una reserva de ese modelo. Presionar Enter para volver al menú.
- **Estadísticas generales.** Ingresar las fechas UTC y el límite del ranking que interesen. Dejar vacío cualquier filtro que no se quiera aplicar.

Para la demo, abrir el cliente TCP en otra terminal con `docker compose --profile cliente run --rm cliente`. Registrar un modelo, seleccionarlo en el cliente administrativo y confirmar o cancelar una reserva desde el cliente TCP. Se pueden abrir varias consolas administrativas a la vez.

El cliente usa `http://estadisticas:8080` dentro de Compose. Para ejecutarlo directamente en Windows, arrancar Estadísticas y ejecutar `dotnet run --project Edison.Admin`. La dirección por defecto es `http://127.0.0.1:8081`. Si se cambió el puerto publicado, definir `EstadisticasUrl` en la terminal con la URL correspondiente.

Estadísticas se publica en todas las interfaces de la PC, así que Admin también se puede abrir desde otra computadora de la red. Reemplazar la IP por la IPv4 de la PC que ejecuta Compose, cuyo firewall debe permitir el puerto:

```powershell
$env:EstadisticasUrl = 'http://192.168.1.10:8081'
dotnet run --project Edison.Admin
```

El servicio no pide login: es una consulta de solo lectura pensada para la red local de la defensa.

La conexión en vivo usa `ws://localhost:8081/ws/estadisticas/modelos/{id}` desde la PC. Se puede inspeccionar con una conexión WebSocket de Postman. El primer mensaje es el estado actual del modelo en JSON. Los siguientes mensajes tienen los mismos campos que la consulta REST por modelo. Un aviso de RabbitMQ lleva a consultar MySQL de nuevo, así que los datos enviados corresponden al estado vigente cuando se hace la consulta.

## Migrar una base del Obligatorio 2

`db/init.sql` solo se ejecuta cuando el volumen de MySQL está vacío. Si ya tenés datos de la entrega anterior, hay que aplicar una vez el script de migración, que agrega el precio a las reservas, el estado `Vendida` y la tabla `ventas`:

```powershell
Get-Content db/migraciones/001_obligatorio3_ventas.sql | docker compose exec -T db sh -c 'MYSQL_PWD="$MYSQL_PASSWORD" mysql -u "$MYSQL_USER" "$MYSQL_DATABASE"'
```

Las reservas que ya existían toman el precio actual de su modelo. El script no es repetible: si se corre dos veces falla en el primer `ALTER TABLE` sin modificar nada.

Para empezar de cero alcanza con borrar el volumen (`docker compose down -v`) y volver a levantar: `init.sql` ya crea el esquema nuevo.

## Datos de prueba

`db/datos_prueba.sql` carga usuarios, modelos, reservas en distintos estados y una venta ya hecha, en las bases `edison` y `edison_pagos`. Se ejecuta una sola vez sobre una base recién creada. `down -v` borra la base local:

```powershell
docker compose down -v
docker compose up -d --wait db
docker compose cp db/datos_prueba.sql db:/tmp/datos_prueba.sql
docker compose exec -T db sh -c 'MYSQL_PWD="$MYSQL_ROOT_PASSWORD" mysql -u root --default-character-set=utf8mb4 < /tmp/datos_prueba.sql'
docker compose up -d pagos comprobantes estadisticas
```

El archivo se copia al contenedor en lugar de pasarlo con `Get-Content` para que PowerShell no cambie los acentos.

Los usuarios son `ana`, `beto` y `carla`, todos con contraseña `1234`. `ana` tiene dos reservas confirmadas listas para pagar: la #2 conserva el precio que tenía el modelo al reservar (95000), aunque hoy vale 99990. `beto` tiene una reserva vendida y una rechazada. `carla` no tiene reservas y es dueña de tres modelos: la baja de Edison Mini (#5) funciona y la de Model S o Model X se rechaza porque tienen reservas activas. El encabezado del archivo detalla el resto.

## Servidor de pagos

`docker compose up -d --build pagos` levanta MySQL, RabbitMQ, el servidor principal y Pagos. La página del catálogo y la API REST quedan en `http://127.0.0.1:8100` (o `HOST_PAGOS_PORT`). Antes hay que definir `JWT_CLAVE` en `.env`, con al menos 32 caracteres.

| Variable | Valor de Compose | Uso |
| --- | --- | --- |
| `HttpPort` | `8100` | Puerto HTTP de la API REST |
| `EdisonGrpcUrl` | `http://servidor:8001` | Dirección gRPC del servidor principal, por la red interna de Compose |
| `JwtClave` | `JWT_CLAVE` de `.env` | Clave con la que se firman los tokens de login (mínimo 32 caracteres) |
| `JwtMinutos` | `60` | Duración de cada token. Opcional: si falta, 60 |
| `DbConnectionString` | conexión a la base `edison_pagos` | El servidor de pagos usa su propia base dentro del mismo MySQL |
| `RabbitMqHost`, `RabbitMqPort`, `RabbitMqUser`, `RabbitMqPassword` | Conexión al servicio `rabbitmq` | Pagos consume los avisos de la cola `catalogo` |

La base `edison_pagos` la crea `db/pagos.sql` cuando el volumen de MySQL está vacío. Sobre un volumen que ya existía hay que ejecutarlo una vez como root (es repetible):

```powershell
Get-Content db/pagos.sql | docker compose exec -T db sh -c 'MYSQL_PWD="$MYSQL_ROOT_PASSWORD" mysql -u root'
```

Prueba rápida del login, con un usuario ya registrado desde el cliente de consola:

```powershell
curl.exe -X POST http://127.0.0.1:8100/api/sesiones -H "Content-Type: application/json" -d '{\"usuario\":\"ana\",\"contrasena\":\"1234\"}'
```

La respuesta trae un `token`. Las rutas REST protegidas lo esperan en el encabezado `Authorization: Bearer <token>`.

### Catálogo web en vivo

1. Abrir `http://localhost:8100` en el navegador e iniciar sesión con un usuario registrado desde el cliente de consola.
2. En una segunda terminal, abrir el cliente TCP con `docker compose --profile cliente run --rm cliente`.
3. Dar de alta o modificar un modelo. También se puede confirmar o cancelar una reserva. Verificar que la página actualiza el nombre, precio y unidades disponibles según corresponda.

La página consulta `GET /api/modelos` en Pagos, que obtiene los datos del servidor principal por gRPC. Pagos consume la cola `catalogo` y envía un aviso por `/ws/catalogo` cada vez que hay cambios. Al recibir un aviso o reconectarse, la página consulta el catálogo de nuevo.

El login entrega el JWT para REST y una cookie `HttpOnly` limitada a `/ws/catalogo` para el navegador. Cerrar sesión elimina la cookie y cierra la conexión de la página.

## Pagos, webhook y ventas

Cuando un pago queda acreditado, el servidor de pagos llama al webhook del servidor principal (`POST /webhooks/pagos` en el puerto `HttpPort`), que registra la venta y pasa la reserva a `Vendida`.

Después de guardar una venta nueva, el servidor publica `venta.confirmada` en RabbitMQ. Comprobantes escribe el archivo en `data/comprobantes-venta` y Estadísticas avisa al cliente administrativo si está siguiendo el modelo.

| Variable | Programa | Valor de Compose | Uso |
| --- | --- | --- | --- |
| `WebhookPagosToken` | servidor y pagos | `WEBHOOK_TOKEN` de `.env` | Token compartido. Pagos lo envía en el encabezado `X-Webhook-Token` y el servidor principal rechaza con 401 cualquier llamada que no lo traiga |
| `WebhookPagosUrl` | pagos | `http://servidor:8002/webhooks/pagos` | Dirección del webhook, por la red interna de Compose |
| `NotificacionesPagoActivas` | pagos | `NOTIFICACIONES_PAGO` de `.env` (`true`) | Con `false` los pagos se acreditan pero no se notifican |
| `ReintentoNotificacionSegundos` | pagos | sin definir (`15`) | Cada cuánto se reintentan las notificaciones que no salieron |
| `PorcentajeAcreditacion` | pagos | `PORCENTAJE_ACREDITACION` de `.env` (`80`) | De cada 100 pagos simulados, cuántos salen acreditados |

Para desactivar las notificaciones, poner `NOTIFICACIONES_PAGO=false` en `.env` y ejecutar `docker compose up -d pagos`. Los pagos que se acrediten mientras tanto quedan con `notificado: false` y la reserva sigue `Confirmada`, sin poder cancelarse. Al volver a `true`, el servidor de pagos envía solo las notificaciones pendientes.

La misma notificación se puede mandar varias veces. La primera responde `201` y publica el evento de venta. Las siguientes responden `200` con la misma venta y `"yaRegistrada": true`.

### Probar el flujo con Postman

```powershell
docker compose up -d --build pagos comprobantes estadisticas
docker compose --profile cliente run --build --rm cliente
```

1. Cargar los [datos de prueba](#datos-de-prueba). Sin ellos, desde el cliente TCP registrar un usuario y un modelo, solicitar una reserva, esperar a que se confirme y completar `usuario`, `contrasena` e `idReserva` en Postman.
2. Importar `Documentacion/Postman/EDISON-Pagos.postman_collection.json`. Con los datos de prueba las variables ya apuntan a `ana` y a su reserva #1.
3. Ejecutar **Iniciar sesión**, **Registrar pago** y **Procesar pago**. La colección usa `Acreditado` como resultado de prueba y toma el token y el ID de pago de las respuestas anteriores. **Procesar pago (sorteo)** reemplaza a **Procesar pago** cuando se quiere que el resultado sea al azar.
4. Verificar el archivo en `data/comprobantes-venta`. Consultar las cifras desde la colección de Estadísticas o el cliente administrativo.
5. Para comprobar la idempotencia, completar `webhookToken` en Postman con el valor de `WEBHOOK_TOKEN` y ejecutar **Reenviar notificación de un pago acreditado**. Debe responder la misma venta con `yaRegistrada: true`.
6. Los pedidos de error esperan estas respuestas: contraseña incorrecta y pedido sin token, 401; notificación sin token, 401; otro pago para una reserva ya vendida, 409; importe distinto del precio de la reserva, 409 (con `idReserva` en una reserva confirmada que no esté vendida, por ejemplo la #2).

### Pagos desde la página web

En la misma página, debajo del catálogo, aparecen **Mis reservas** y **Mis pagos** del usuario que inició sesión. Las reservas se hacen desde el cliente de consola.

1. En una reserva `Confirmada`, tocar **Pagar**. Se registra un pago `Pendiente` y la reserva queda con pago en curso: ya no se puede cancelar.
2. En el pago, tocar **Acreditar** (o **Rechazar**, o **Procesar** para que el resultado sea al azar).
3. Si se acreditó, el servidor de pagos avisa al servidor principal por el webhook y la reserva pasa a `Vendida`. Si se rechazó, la reserva vuelve a admitir un pago.

## Multi-stage build del servidor principal

`Edison.Server/Dockerfile` construye la imagen en dos etapas: la primera compila con la imagen SDK y la segunda copia solo los archivos publicados sobre la imagen de runtime de ASP.NET. `Edison.Server/Dockerfile.single` conserva la versión anterior, de una sola etapa, para poder comparar.

Para repetir la medición:

```powershell
docker build -f Edison.Server/Dockerfile.single -t edison-servidor-single .
docker build -f Edison.Server/Dockerfile -t edison-servidor-multi .
docker images edison-servidor-single
docker images edison-servidor-multi
```

Medido el 20/11/2026 con Docker 28.0.1 y las imágenes `sdk:10.0` y `aspnet:10.0`:

| | Single-stage | Multi-stage | Diferencia |
| --- | --- | --- | --- |
| Tamaño que muestra `docker images` | 1,62 GB | 369 MB | 4,4 veces menos |
| Tamaño que informa `docker image inspect` | 474 314 716 bytes (452 MiB) | 105 350 179 bytes (100 MiB) | 4,5 veces menos |
| Capas | 17 | 8 | 9 menos |

Por qué conviene el multi-stage:

- **Tamaño.** La imagen de una etapa arrastra el SDK completo (compilador, NuGet, herramientas de Protobuf), que solo hace falta para compilar. Menos tamaño es menos tiempo para descargarla y subirla y menos disco en cada máquina que la ejecuta.
- **Contenido.** La imagen de una etapa incluye el código fuente y la caché de paquetes. La de dos etapas lleva solo los binarios publicados.
- **Superficie de ataque.** La imagen final no tiene compilador ni herramientas de build que alguien pueda aprovechar si entra al contenedor.
- **El build no cambia.** Se sigue compilando dentro de Docker, sin instalar .NET en la máquina; la diferencia es qué se guarda al final.

Los números dependen de la versión de las imágenes base, así que conviene volver a medir antes de pasarlos a la documentación.
