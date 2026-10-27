# Ejecutar EDISON con Docker

Los Dockerfiles construyen servidor y cliente para Linux con .NET 10. Se usa una sola etapa por imagen, según el material del curso. No se reutilizan los ejecutables Windows del obligatorio 1.

## Antes de empezar

1. Instalar y abrir Docker Desktop.
2. Esperar a que indique **Engine running**. Docker Desktop debe usar **Linux containers**.
3. Abrir PowerShell en la raíz del repositorio y comprobar:

   ```powershell
   docker info --format '{{.OSType}}'
   docker compose version
   ```

   El primer comando debe imprimir `linux`. Si falla, el motor todavía no está listo. No hace falta modificar código ni hacer `dotnet publish` en Windows.

## Construir y ejecutar

Desde la raíz del repositorio:

```powershell
docker compose build
docker compose up -d servidor
docker compose ps
docker compose logs servidor
docker compose run --rm cliente
```

- `build` construye las dos imágenes a partir del código actual. La primera vez descarga la imagen SDK de .NET 10 y restaura los paquetes; puede tardar.
- `up -d servidor` inicia el servidor en segundo plano y publica el puerto 8000 de la PC hacia el puerto 8000 del contenedor.
- `ps` permite verificar que el servidor siga en ejecución. `logs servidor` muestra sus mensajes; debería verse `Escuchando en puerto: 8000`.
- `run --rm cliente` crea un cliente interactivo y lo elimina al salir. Se puede abrir otra ventana de PowerShell y ejecutar el mismo comando para un segundo cliente. Cuando pregunte la IP o nombre del servidor, presionar Enter: dentro de Compose, `servidor` se resuelve por la red de Docker.

Para terminar, salir de los clientes con la opción del menú y ejecutar:

```powershell
docker compose down
```

`down` detiene y quita contenedores y red, pero no borra los archivos de `data/`. No usar `docker compose down -v` cuando se quieran conservar datos de la base que se añadirá después.

Si se cambia el código, ejecutar otra vez `docker compose build` y `docker compose up -d servidor` antes de probarlo. Si el puerto 8000 de la PC está ocupado, copiar `.env.example` a `.env`, cambiar `HOST_SERVER_PORT` (por ejemplo a `8001`) y volver a iniciar. El puerto interno sigue siendo 8000.

## Archivos visibles desde Windows

Compose monta carpetas del repositorio en los contenedores:

| Carpeta en la PC | Ruta en el contenedor | Uso |
| --- | --- | --- |
| `data/imagenes` | `/data/imagenes` del servidor | Imágenes guardadas de los modelos |
| `data/comprobantes` | `/data/comprobantes` del servidor | Comprobantes: un `comprobante-reserva-N.txt` por cada reserva confirmada |
| `data/subidas` | `/data/subidas` del cliente | Archivos que el cliente puede subir |
| `data/descargas` | `/data/descargas` del cliente | Imágenes descargadas por el cliente |

Para subir una imagen, colocar el JPG o PNG en `data/subidas` de Windows y, cuando el cliente pida la ruta, escribir `/data/subidas/nombre.jpg`. Una ruta como `C:\Users\...` no existe dentro del contenedor Linux. Para descargar, al preguntar la carpeta destino, presionar Enter: la carpeta actual del cliente es `/data/descargas`, que corresponde a `data/descargas` en Windows.

Las imágenes ya no se borran automáticamente al iniciar o apagar el servidor. Mientras los modelos sigan en memoria, reiniciar el servidor aún hace perder los modelos y puede dejar imágenes sin referencia; la persistencia coherente se completa al migrar modelos y reservas a SQL. Borrar o reemplazar un modelo sigue intentando borrar únicamente la imagen correspondiente.

## Variables de entorno

`SettingsManager` lee variables de entorno con el mismo nombre de cada clave. En Linux las mayúsculas y minúsculas importan. Una variable obligatoria ausente provoca un error que nombra la clave y no inicia ese programa. Compose y los Dockerfiles proveen los valores de esta tabla; `.env.example` solo ofrece valores para cambiar el puerto publicado y el tiempo de reserva. Un archivo `.env` por sí solo no configura una ejecución directa con `dotnet run`: Compose lo procesa cuando se usa Compose.

| Variable | Programa | Valor de Compose | Uso |
| --- | --- | --- | --- |
| `ServerIp` | servidor | `0.0.0.0` | Escuchar en todas las interfaces del contenedor |
| `ServerPort` | ambos | `8000` | Puerto TCP interno |
| `TiempoReservaSegundos` | servidor | `10` | Tiempo para resolver reservas pendientes |
| `ImagesPath` | servidor | `/data/imagenes` | Ruta de imágenes; también admite ruta relativa al ejecutable |
| `ComprobantesPath` | servidor | `/data/comprobantes` | Ruta de comprobantes de reservas confirmadas; también admite ruta relativa al ejecutable |
| `LocalIp`, `LocalPort` | cliente actual | `0.0.0.0`, `0` | Interfaz local y puerto efímero |
| `ServerIp` | cliente | `servidor` | Nombre de servicio que resuelve Docker; también acepta una IPv4 manual |

`DbConnectionString` está definida como clave de configuración, pero no se usa hasta el PR de SQL. No se pone ninguna contraseña en el repositorio ni en los Dockerfiles.

Para ejecutar fuera de Docker, definir las variables requeridas en la terminal antes de `dotnet run`. Ejemplo de servidor en PowerShell:

```powershell
$env:ServerIp = '0.0.0.0'
$env:ServerPort = '8000'
$env:TiempoReservaSegundos = '10'
$env:ImagesPath = 'Imagenes'
$env:ComprobantesPath = 'Comprobantes'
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
