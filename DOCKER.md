# Ejecutar EDISON con Docker

Los Dockerfiles construyen servidor y cliente para Linux con .NET 10. Se usa una sola etapa por imagen, según el material del curso. No se reutilizan los ejecutables Windows del obligatorio 1.

## Antes de empezar

1. Instalar y abrir Docker Desktop.
2. Esperar a que indique **Engine running**. Docker Desktop debe usar **Linux containers**.
3. Copiar `.env.example` a `.env` y reemplazar `DB_ROOT_PASSWORD` y `DB_PASSWORD` por contraseñas propias. `.env` está ignorado por Git: no subirlo al repositorio.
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
docker compose up -d servidor
docker compose ps
docker compose logs db servidor
docker compose --profile cliente run --rm cliente
```

- `--profile cliente build` construye las dos imágenes de la aplicación a partir del código actual y descarga la imagen SDK de .NET 10 si falta. El primer `up` descarga MySQL 8.4; ambos pasos pueden tardar.
- `up -d servidor` inicia primero MySQL, espera a que responda a una consulta de prueba y luego inicia el servidor. Publica el puerto 8000 de la PC hacia el contenedor.
- `ps` permite verificar que `db` esté healthy y `servidor` siga en ejecución. En `logs` debería verse `Escuchando en puerto: 8000`.
- `--profile cliente run --rm cliente` crea un cliente interactivo y lo elimina al salir. Se puede abrir otra ventana de PowerShell y ejecutar el mismo comando para un segundo cliente. Cuando pregunte la IP o nombre del servidor, presionar Enter: dentro de Compose, `servidor` se resuelve por la red de Docker.

Para terminar, salir de los clientes con la opción del menú y ejecutar:

```powershell
docker compose --profile cliente down
```

`down` detiene y quita contenedores y red, pero **conserva** las carpetas de `data/` y el volumen `mysql_data`, donde MySQL guarda usuarios, modelos, reservas e historial. No usar `docker compose down -v` si se quieren conservar esos datos.

Si se cambia el código, ejecutar otra vez `docker compose --profile cliente build` y `docker compose up -d servidor` antes de probarlo. Si el puerto 8000 de la PC está ocupado, cambiar `HOST_SERVER_PORT` en `.env` (por ejemplo a `8001`) y volver a iniciar. El puerto interno sigue siendo 8000.

El esquema inicial está en `db/init.sql`. La imagen oficial de MySQL lo ejecuta **solo cuando `mysql_data` está vacío**. Cambiar ese archivo después no actualiza automáticamente una base ya creada; los cambios futuros requieren una migración explícita. Cambiar las contraseñas en `.env` tampoco altera las credenciales de una base ya inicializada.

## Archivos visibles desde Windows

Compose monta carpetas del repositorio en los contenedores:

| Carpeta en la PC | Ruta en el contenedor | Uso |
| --- | --- | --- |
| `data/imagenes` | `/data/imagenes` del servidor | Imágenes guardadas de los modelos |
| `data/comprobantes` | `/data/comprobantes` del servidor | Comprobantes: un `comprobante-reserva-N.txt` por cada reserva confirmada |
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
| `LocalIp`, `LocalPort` | cliente actual | `0.0.0.0`, `0` | Interfaz local y puerto efímero |
| `ServerIp` | cliente | `servidor` | Nombre de servicio que resuelve Docker; también acepta una IPv4 manual |

El servidor principal escucha en tres puertos: `ServerPort` para el protocolo TCP propio del cliente de consola, `GrpcPort` para gRPC y `HttpPort` para HTTP. Tienen que ser distintos: gRPC usa HTTP/2 y, sin TLS, no puede compartir puerto con HTTP/1.1. Para comprobar que el host web levantó: `curl http://127.0.0.1:8002/salud`.

MySQL publica el puerto `3306` del contenedor únicamente en `127.0.0.1:3307` de la PC (o `HOST_DB_PORT` si se cambia en `.env`). No queda expuesto a otras máquinas de la red. No se ponen contraseñas reales en el repositorio ni en los Dockerfiles.

Para ejecutar el servidor fuera de Docker, levantar primero la base con `docker compose up -d db` y definir las variables requeridas en la terminal antes de `dotnet run`. Ejemplo en PowerShell (reemplazar `TU_CLAVE` por el valor de `DB_PASSWORD` de tu `.env`):

```powershell
$env:ServerIp = '0.0.0.0'
$env:ServerPort = '8000'
$env:TiempoReservaSegundos = '10'
$env:ImagesPath = 'Imagenes'
$env:ComprobantesPath = 'Comprobantes'
$env:GrpcPort = '8001'
$env:HttpPort = '8002'
$env:DbConnectionString = 'Server=127.0.0.1;Port=3307;Database=edison;User ID=edison;Password=TU_CLAVE'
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

## Migrar una base del Obligatorio 2

`db/init.sql` solo se ejecuta cuando el volumen de MySQL está vacío. Si ya tenés datos de la entrega anterior, hay que aplicar una vez el script de migración, que agrega el precio a las reservas, el estado `Vendida` y la tabla `ventas`:

```powershell
Get-Content db/migraciones/001_obligatorio3_ventas.sql | docker compose exec -T db sh -c 'MYSQL_PWD="$MYSQL_PASSWORD" mysql -u "$MYSQL_USER" "$MYSQL_DATABASE"'
```

Las reservas que ya existían toman el precio actual de su modelo. El script no es repetible: si se corre dos veces falla en el primer `ALTER TABLE` sin modificar nada.

Para empezar de cero alcanza con borrar el volumen (`docker compose down -v`) y volver a levantar: `init.sql` ya crea el esquema nuevo.
