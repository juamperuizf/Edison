using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Edison.Network;
using Edison.Network.Entities;
using Edison.Network.Eventos;
using Edison.Server.Http;
using Edison.Server.Modulos;
using MySqlConnector;
using RabbitMQClientException = RabbitMQ.Client.Exceptions.RabbitMQClientException;

namespace Edison.Server;

class Server
{
    private const int PUERTO_MINIMO = 1;
    private const int TIEMPO_RESERVA_SEGUNDOS_MINIMO = 1;
    private const int CANTIDAD_CAMPOS_MODIFICAR_VEHICULO = 6;

    private static string _carpetaImagenes = string.Empty;

    static async Task Main(string[] args)
    {
        IPEndPoint localEndPoint;
        int tiempoReservaSegundos;
        int puertoGrpc;
        int puertoHttp;
        int puertoRabbitMq;
        string tokenWebhookPagos;
        string carpetaComprobantes;

        // Configuración con SettingsManager (S14), sin valores por defecto silenciosos: si falta una
        // clave o un valor es inválido, el servidor avisa qué corregir y no llega a levantar el socket.
        try
        {
            IPAddress ip = LeerIpConfig(ConfigKeys.ServerIp);
            int puerto = LeerEnteroConfig(ConfigKeys.ServerPort, PUERTO_MINIMO, IPEndPoint.MaxPort);
            tiempoReservaSegundos =
                LeerEnteroConfig(ConfigKeys.TiempoReservaSegundos, TIEMPO_RESERVA_SEGUNDOS_MINIMO, int.MaxValue);
            _carpetaImagenes = LeerRutaConfig(ConfigKeys.ImagesPath);
            carpetaComprobantes = LeerRutaConfig(ConfigKeys.ComprobantesPath);
            puertoGrpc = LeerEnteroConfig(ConfigKeys.GrpcPort, PUERTO_MINIMO, IPEndPoint.MaxPort);
            puertoHttp = LeerEnteroConfig(ConfigKeys.HttpPort, PUERTO_MINIMO, IPEndPoint.MaxPort);
            tokenWebhookPagos = SettingsManager.Read(ConfigKeys.WebhookPagosToken);

            if (puerto == puertoGrpc || puerto == puertoHttp || puertoGrpc == puertoHttp)
            {
                throw new ConfigurationErrorsException(
                    $"'{ConfigKeys.ServerPort}', '{ConfigKeys.GrpcPort}' y '{ConfigKeys.HttpPort}' " +
                    "deben ser tres puertos distintos.");
            }

            puertoRabbitMq = LeerEnteroConfig(ConfigKeys.RabbitMqPort, PUERTO_MINIMO, IPEndPoint.MaxPort);

            localEndPoint = new IPEndPoint(ip, puerto);
        }
        catch (ConfigurationErrorsException ex)
        {
            Console.WriteLine($"Error de configuración, el servidor no se inicia: {ex.Message}");
            return;
        }

        try
        {
            await DbContext.VerificarConexionAsync();
        }
        catch (ConfigurationErrorsException ex)
        {
            Console.WriteLine($"Error de configuración de la base, el servidor no se inicia: {ex.Message}");
            return;
        }
        catch (MySqlException ex)
        {
            Console.WriteLine($"No se pudo acceder a la base de datos: {ex.Message}");
            return;
        }

        PublicadorEventos publicador;
        try
        {
            publicador = await PublicadorEventos.ConectarAsync(puertoRabbitMq);
        }
        catch (Exception ex) when (ex is ConfigurationErrorsException or RabbitMQClientException
                                   or IOException or OperationCanceledException)
        {
            Console.WriteLine($"No se pudo iniciar la publicación en RabbitMQ: {ex.Message}");
            return;
        }

        await using PublicadorEventos eventos = publicador;

        LimpiarTemporales(_carpetaImagenes);
        LimpiarTemporales(carpetaComprobantes);

        TcpListener listener = new TcpListener(localEndPoint);

        // Un puerto ocupado o una IP que no es de esta máquina son errores de configuración: se avisa
        // qué revisar y se termina sin arrancar las tareas, en vez de caer con una excepción sin atrapar.
        try
        {
            listener.Start(10);

            Console.WriteLine($"Servidor asociado a: {localEndPoint.Address}:{localEndPoint.Port}");
            Console.WriteLine($"Escuchando en puerto: {localEndPoint.Port}");
        }
        catch (SocketException ex)
        {
            Console.WriteLine(
                $"No se pudo escuchar en {localEndPoint.Address}:{localEndPoint.Port}: {ex.Message.TrimEnd('.')}. " +
                $"Revisá las variables {ConfigKeys.ServerIp} y {ConfigKeys.ServerPort}.");
            listener.Stop();
            return;
        }

        // Reemplaza a las banderas de control de los bucles (SR4): 'q' en la consola lo cancela y
        // el token corta la espera de conexiones, la de cada cliente y la de las reservas pendientes.
        using CancellationTokenSource apagado = new CancellationTokenSource();
        CancellationToken token = apagado.Token;

        // Host web para gRPC y HTTP. Corre en el mismo proceso que el TcpListener: StartAsync deja
        // a Kestrel escuchando en sus puertos y vuelve enseguida, sin bloquear el bucle de abajo.
        WebApplication hostHttp = HostHttp.Construir(
            localEndPoint.Address, puertoGrpc, puertoHttp, tokenWebhookPagos, eventos);

        try
        {
            await hostHttp.StartAsync();

            Console.WriteLine($"gRPC escuchando en puerto: {puertoGrpc}");
            Console.WriteLine($"HTTP escuchando en puerto: {puertoHttp}");
        }
        catch (IOException ex)
        {
            // Kestrel avisa un puerto ocupado con una IOException (AddressInUseException).
            Console.WriteLine(
                $"No se pudo levantar el host web: {ex.Message.TrimEnd('.')}. " +
                $"Revisá las variables {ConfigKeys.GrpcPort} y {ConfigKeys.HttpPort}.");
            listener.Stop();
            await hostHttp.DisposeAsync();
            return;
        }

        // Ctrl+C o 'docker stop' los recibe el host web. Se enganchan al mismo token que la 'q',
        // así las dos formas de apagar siguen un único camino.
        hostHttp.Lifetime.ApplicationStopping.Register(apagado.Cancel);

        // Cada reserva Pendiente se resuelve con su propia tarea (CR5, ver ReservasPendientes).
        TimeSpan tiempoResolucion = TimeSpan.FromSeconds(tiempoReservaSegundos);
        GeneradorComprobantes comprobantes = new GeneradorComprobantes(carpetaComprobantes);
        ReservasPendientes reservasPendientes = new ReservasPendientes(tiempoResolucion, comprobantes, eventos, token);

        // Si el proceso terminó entre el commit de una confirmación y la escritura
        // del archivo, reconstruimos el comprobante desde los datos persistidos.
        int confirmadasRevisadas = 0;

        foreach (Reserva confirmada in await DbContext.Instance.ObtenerReservasConfirmadasAsync())
        {
            await comprobantes.GenerarAsync(confirmada);
            confirmadasRevisadas++;
        }

        // Las reservas Pendientes sobreviven en MySQL. Al arrancar, se programa el tiempo
        // que les falte desde la solicitud original, o se resuelven enseguida si ya vencieron.
        DateTime ahora = DateTime.Now;
        int pendientesReprogramadas = 0;

        foreach (Reserva pendiente in await DbContext.Instance.ObtenerReservasPendientesAsync())
        {
            TimeSpan espera = pendiente.FechaSolicitud + tiempoResolucion - ahora;
            reservasPendientes.Programar(pendiente.Id, espera < TimeSpan.Zero ? TimeSpan.Zero : espera);
            pendientesReprogramadas++;
        }

        // GenerarAsync no informa si escribió el archivo, por eso se cuentan las Confirmadas revisadas.
        Console.WriteLine(
            $"Reservas pendientes reprogramadas: {pendientesReprogramadas}. " +
            $"Confirmadas revisadas para comprobantes: {confirmadasRevisadas}.");

        // Consola que permite un cierre controlado del servidor (SR4). Console.ReadLine bloquea y
        // .NET no tiene lectura asincrónica real de consola, así que se ejecuta en el pool de hilos
        // para no frenar el bucle de aceptación. Es el único Task.Run del servidor.
        Task tareaConsola = Task.Run(() => EscucharApagado(apagado));

        // Una tarea por cliente. La lista la usa solo este bucle, así que no lleva lock;
        // se guardan las tareas para esperarlas al apagar.
        List<Task> tareasClientes = new List<Task>();

        while (!token.IsCancellationRequested)
        {
            try
            {
                TcpClient cliente = await listener.AcceptTcpClientAsync(token);

                tareasClientes.RemoveAll(t => t.IsCompleted);

                // Llamar al método async ya pone en marcha la atención del cliente: avanza por su
                // cuenta en cada await y el bucle sigue aceptando conexiones sin esperarla.
                tareasClientes.Add(HandleClientAsync(cliente, reservasPendientes, eventos, token));
            }
            catch (OperationCanceledException)
            {
                // 'q' canceló el token mientras se esperaba una conexión: la condición del while
                // termina el bucle.
            }
            catch (SocketException ex)
            {
                // Falla al aceptar una conexión puntual: no es motivo para dejar de atender al resto.
                Console.WriteLine($"No se pudo aceptar una conexión: {ex.Message}");
            }
        }

        listener.Stop();

        // Deja de aceptar llamadas gRPC/HTTP y espera a que terminen las que están en curso.
        await hostHttp.StopAsync();
        await hostHttp.DisposeAsync();

        // Esperamos a que terminen las tareas de clientes y de fondo. Las reservas van después de los
        // clientes: un cliente que estaba terminando un pedido de reserva todavía puede programar una.
        await Task.WhenAll(tareasClientes);
        await reservasPendientes.EsperarTodasAsync();

        // Si el apagado vino por Ctrl+C o 'docker stop', la tarea de consola sigue bloqueada en
        // ReadLine y no hay forma de despertarla: no se la espera, termina con el proceso.
        if (tareaConsola.IsCompleted)
        {
            await tareaConsola;
        }

        Console.WriteLine("Servidor detenido.");
    }

    private static string LeerRutaConfig(string clave)
    {
        string valor = SettingsManager.Read(clave);

        try
        {
            string ruta = Path.IsPathRooted(valor)
                ? valor
                : Path.Combine(AppContext.BaseDirectory, valor);

            return Path.GetFullPath(ruta);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new ConfigurationErrorsException(
                $"'{clave}' no es una ruta válida (valor actual: '{valor}').", ex);
        }
    }

    private static void LimpiarTemporales(string carpeta)
    {
        if (!Directory.Exists(carpeta))
            return;

        try
        {
            foreach (string ruta in Directory.EnumerateFiles(carpeta, "*.part"))
            {
                try
                {
                    File.Delete(ruta);
                }
                catch (IOException ex)
                {
                    Console.WriteLine($"No se pudo limpiar '{ruta}': {ex.Message}");
                }
                catch (UnauthorizedAccessException ex)
                {
                    Console.WriteLine($"Sin permiso para limpiar '{ruta}': {ex.Message}");
                }
            }
        }
        catch (IOException ex)
        {
            Console.WriteLine($"No se pudo revisar la carpeta '{carpeta}': {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.WriteLine($"Sin permiso para revisar la carpeta '{carpeta}': {ex.Message}");
        }
    }

    // TryParse en vez de Parse: así el mensaje dice qué clave está mal y con qué valor, en lugar
    // del FormatException/OverflowException genérico que no nombra la clave.
    private static IPAddress LeerIpConfig(string clave)
    {
        string valor = SettingsManager.Read(clave);

        if (!IPAddress.TryParse(valor, out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ConfigurationErrorsException(
                $"'{clave}' debe ser una dirección IPv4 válida (valor actual: '{valor}').");
        }

        return ip;
    }

    private static int LeerEnteroConfig(string clave, int minimo, int maximo)
    {
        string valor = SettingsManager.Read(clave);

        if (!int.TryParse(valor, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numero) ||
            numero < minimo || numero > maximo)
        {
            throw new ConfigurationErrorsException(
                $"'{clave}' debe ser un número entero entre {minimo} y {maximo} (valor actual: '{valor}').");
        }

        return numero;
    }

    // Espera un comando por consola para apagar el servidor de forma controlada (SR4). Con 'q'
    // cancela el token: eso corta la espera de conexiones, la espera del próximo pedido de cada
    // cliente y la de cada reserva pendiente, sin tener que cerrar sockets a la fuerza para desbloquearlas.
    private static void EscucharApagado(CancellationTokenSource apagado)
    {
        Console.WriteLine("Escriba 'q' y presione Enter para apagar el servidor.");
        bool escuchandoConsola = true;

        while (escuchandoConsola)
        {
            string? comando = Console.ReadLine();

            if (comando == null)
            {
                // Consola cerrada (por ejemplo, entrada redirigida que llegó a su fin): esta tarea
                // no tiene más nada que escuchar, pero el servidor sigue corriendo.
                escuchandoConsola = false;
            }
            else if (comando.Trim().Equals("q", StringComparison.OrdinalIgnoreCase))
            {
                escuchandoConsola = false;
                apagado.Cancel();
            }
        }
    }

    private const string ERROR_BASE_DATOS =
        "No se pudo completar la operación por un problema con la base de datos. Probá de nuevo.";

    // Atiende a un cliente hasta que se desconecta o se apaga el servidor. Todas las excepciones
    // se atrapan acá: la tarea siempre termina bien, así el Task.WhenAll del apagado no falla.
    public static async Task HandleClientAsync(
        TcpClient cliente, ReservasPendientes reservasPendientes, PublicadorEventos eventos, CancellationToken token)
    {
        Console.WriteLine("Cliente conectado.");
        bool conectado = true;

        // Una sesión por conexión, usada solo por esta tarea (ver SesionCliente): muere con la
        // conexión, así que cerrar el cliente con la X no deja ninguna sesión colgada en el servidor.
        SesionCliente sesion = new SesionCliente();

        try
        {
            // Un solo stream por conexión; es del TcpClient, así que lo cierra el finally de abajo.
            NetworkStream stream = cliente.GetStream();

            while (conectado)
            {
                try
                {
                    FrameHeader header = await Frame.ReceiveHeaderAsync(stream, token);
                    if (header.Header != ProtocolConstants.REQ)
                        throw new ProtocolException("Se esperaba una solicitud REQ.");

                    if (header.Cmd == ProtocolConstants.CMD_ALTA_VEHICULO ||
                        header.Cmd == ProtocolConstants.CMD_MODIFICAR_VEHICULO)
                    {
                        if (!sesion.EstaAutenticada)
                        {
                            await StreamTransfer.CopyExactlyAsync(stream, Stream.Null, header.DataLength, token);
                            await Respuestas.EnviarErrorAsync(stream, header.Cmd, "Debe iniciar sesión.");
                            continue;
                        }

                        string? temporal = null;
                        try
                        {
                            (byte[] metadata, temporal) = await RecibirCargaImagenAsync(
                                stream, header.DataLength, token);
                            if (header.Cmd == ProtocolConstants.CMD_ALTA_VEHICULO)
                                await ManejarAltaVehiculoAsync(stream, header.Cmd, metadata, temporal, sesion, eventos);
                            else
                                await ManejarModificarVehiculoAsync(stream, header.Cmd, metadata, temporal, sesion, eventos);
                        }
                        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException
                                                   or OverflowException or ArgumentException)
                        {
                            Console.WriteLine($"Datos inválidos en el pedido (cmd={header.Cmd}): {ex.Message}");
                            await Respuestas.EnviarErrorAsync(stream, header.Cmd, "Datos inválidos en el pedido.");
                        }
                        catch (MySqlException ex)
                        {
                            Console.WriteLine($"Error de la base de datos (cmd={header.Cmd}): {ex.Message}");
                            await Respuestas.EnviarErrorAsync(stream, header.Cmd, ERROR_BASE_DATOS);
                        }
                        finally
                        {
                            BorrarImagenSiExiste(temporal);
                        }
                    }
                    else
                    {
                        byte[] data = await new NetworkDataHelper(stream)
                            .ReceiveAsync(header.DataLength, token);
                        await ProcesarComandoAsync(stream,
                            new Frame(header.Header, header.Cmd, data), sesion, reservasPendientes, eventos);
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    Console.WriteLine("Conexión cerrada por apagado del servidor.");
                    conectado = false;
                }
                catch (SocketException ex)
                {
                    Console.WriteLine($"Cliente desconectado: {ex.Message}");
                    conectado = false;
                }
                catch (ProtocolException ex)
                {
                    Console.WriteLine($"Trama malformada, se corta la conexión con el cliente: {ex.Message}");
                    conectado = false;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Frame inválido o error inesperado atendiendo al cliente: {ex.Message}");
                    conectado = false;
                }
            }
        }
        catch (InvalidOperationException ex)
        {
            // GetStream falla si la conexión ya no está abierta cuando arranca la tarea
            Console.WriteLine($"Frame inválido o error inesperado atendiendo al cliente: {ex.Message}");
        }
        finally
        {
            // Cierra también el stream
            cliente.Close();
        }
    }

    private static async Task ProcesarComandoAsync(
        NetworkStream stream, Frame requestFrame, SesionCliente sesion,
        ReservasPendientes reservasPendientes, PublicadorEventos eventos)
    {
        short cmd = requestFrame.Cmd;

        // Solo login y registro se aceptan sin sesión (CR1). Se chequea acá, una sola vez, para que
        // ningún handler pueda olvidarse de hacerlo y para que todos tomen el usuario de la sesión.
        if (cmd != ProtocolConstants.CMD_LOGIN &&
            cmd != ProtocolConstants.CMD_REGISTRO_USUARIO &&
            !sesion.EstaAutenticada)
        {
            await Respuestas.EnviarErrorAsync(stream, cmd, "Debe iniciar sesión.");
            return;
        }

        // Datos de negocio mal formados (campos faltantes, números o fechas inválidas) responden ER
        // y la conexión sigue abierta: la trama en sí es válida, solo el contenido no lo es.
        // SocketException y ProtocolException no se atrapan acá: siguen subiendo y cortan la
        // conexión en HandleClientAsync, igual que cualquier otra excepción no prevista, porque ahí no
        // sabemos en qué estado quedó el stream.
        try
        {
            switch (cmd)
            {
                case ProtocolConstants.CMD_LOGIN:
                    await AutenticacionHandlers.ManejarLoginAsync(stream, cmd, requestFrame.Data, sesion);
                    break;

                case ProtocolConstants.CMD_REGISTRO_USUARIO:
                    await AutenticacionHandlers.ManejarRegistroAsync(stream, cmd, requestFrame.Data, sesion);
                    break;

                case ProtocolConstants.CMD_LOGOUT:
                    await AutenticacionHandlers.ManejarLogoutAsync(stream, cmd, requestFrame.Data, sesion);
                    break;

                case ProtocolConstants.CMD_LISTAR_VEHICULOS:
                    await ManejarListarVehiculosAsync(stream, cmd);
                    break;

                case ProtocolConstants.CMD_RESERVAR:
                    await ReservasHandlers.ManejarReservarAsync(
                        stream, cmd, requestFrame.Data, sesion, reservasPendientes);
                    break;

                case ProtocolConstants.CMD_CANCELAR_RESERVA:
                    await ReservasHandlers.ManejarCancelarReservaAsync(
                        stream, cmd, requestFrame.Data, sesion, reservasPendientes, eventos);
                    break;

                case ProtocolConstants.CMD_MIS_RESERVAS:
                    await ReservasHandlers.ManejarMisReservasAsync(stream, cmd, sesion);
                    break;

                case ProtocolConstants.CMD_ELIMINAR_VEHICULO:
                    await ManejarEliminarVehiculoAsync(stream, cmd, requestFrame.Data, sesion, eventos);
                    break;

                case ProtocolConstants.CMD_HISTORIAL:
                    await ManejarHistorialAsync(stream, cmd, sesion);
                    break;

                case ProtocolConstants.CMD_DESCARGAR_IMAGEN:
                    await ManejarDescargarImagenAsync(stream, cmd, requestFrame.Data);
                    break;

                default:
                    await Respuestas.EnviarErrorAsync(stream, cmd, "Comando no soportado.");
                    break;
            }
        }
        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or OverflowException or ArgumentException)
        {
            Console.WriteLine($"Datos inválidos en el pedido (cmd={cmd}): {ex.Message}");
            await Respuestas.EnviarErrorAsync(stream, cmd, "Datos inválidos en el pedido.");
        }
        catch (MySqlException ex)
        {
            // El pedido ya se leyó completo y todavía no se respondió: la conexión puede seguir.
            Console.WriteLine($"Error de la base de datos (cmd={cmd}): {ex.Message}");
            await Respuestas.EnviarErrorAsync(stream, cmd, ERROR_BASE_DATOS);
        }
    }

    // El encabezado conserva LARGO como total de DATOS. Solo metadata va a un arreglo;
    // los bytes de imagen se copian a un temporal de a 32 KiB.
    private static async Task<(byte[] Metadata, string? Temporal)> RecibirCargaImagenAsync(
        NetworkStream stream, int dataLength, CancellationToken token)
    {
        if (dataLength < sizeof(int))
            throw new ProtocolException("Falta el largo de la metadata.");

        var helper = new NetworkDataHelper(stream);
        byte[] largoBytes = await helper.ReceiveAsync(sizeof(int), token);
        int largoMetadata = BitConverter.ToInt32(largoBytes, 0);
        if (largoMetadata < 0 || largoMetadata > dataLength - sizeof(int))
            throw new ProtocolException("Largo de metadata inválido.");

        byte[] metadata = await helper.ReceiveAsync(largoMetadata, token);
        int largoImagen = dataLength - sizeof(int) - largoMetadata;
        if (largoImagen == 0)
            return (metadata, null);

        Directory.CreateDirectory(_carpetaImagenes);
        string temporal = Guid.NewGuid().ToString("N") + ".part";
        string ruta = Path.Combine(_carpetaImagenes, temporal);
        try
        {
            await using FileStream archivo = new FileStream(ruta, FileMode.CreateNew,
                FileAccess.Write, FileShare.None, StreamTransfer.BLOCK_SIZE, useAsync: true);
            await StreamTransfer.CopyExactlyAsync(stream, archivo, largoImagen, token);
            return (metadata, temporal);
        }
        catch
        {
            BorrarImagenSiExiste(temporal);
            throw;
        }
    }

    // Payload: [4 bytes largo de metadata][metadata = ModeloVehiculo.Serialize(), con Id=0 y
    // UnidadesDisponibles=UnidadesReservadas=0 como placeholders][bytes de la imagen]
    private static async Task ManejarAltaVehiculoAsync(
        NetworkStream stream,
        short cmd,
        byte[] metadataBytes,
        string? temporal,
        SesionCliente sesion,
        PublicadorEventos eventos)
    {
        string metadata = Encoding.UTF8.GetString(metadataBytes);

        ModeloVehiculo modelo = ModeloVehiculo.Deserialize(metadata);
        modelo.NombreModelo = modelo.NombreModelo.Trim();

        if (!ValidacionCampos.EsNombreValido(modelo.NombreModelo) ||
            !ValidacionCampos.EsCampoValido(modelo.Descripcion) ||
            modelo.Precio <= 0 ||
            modelo.StockInicial < 0)
        {
            await Respuestas.EnviarErrorAsync(
                stream, cmd, "Los datos del modelo no son válidos.");
            return;
        }

        if (temporal == null &&
            !string.IsNullOrWhiteSpace(modelo.NombreImagen))
        {
            await Respuestas.EnviarErrorAsync(
                stream, cmd, "Se indicó una imagen sin enviar su contenido.");
            return;
        }

        if (temporal != null &&
            string.IsNullOrWhiteSpace(modelo.NombreImagen))
        {
            await Respuestas.EnviarErrorAsync(
                stream, cmd, "Falta el nombre de la imagen enviada.");
            return;
        }

        string nombreImagenGuardada = string.Empty;

        if (temporal != null)
        {
            string extension = Path.GetExtension(modelo.NombreImagen)
                .ToLowerInvariant();

            if (extension != ".jpg" &&
                extension != ".jpeg" &&
                extension != ".png")
            {
                await Respuestas.EnviarErrorAsync(
                    stream, cmd, "La imagen debe ser JPG o PNG.");
                return;
            }

            // Usamos únicamente la extensión recibida.
            // El nombre y la ruta del archivo los decide el servidor.
            nombreImagenGuardada = Guid.NewGuid().ToString("N") + extension;

            string carpetaImagenes = _carpetaImagenes;

            try
            {
                Directory.CreateDirectory(carpetaImagenes);

                File.Move(Path.Combine(carpetaImagenes, temporal),
                    Path.Combine(carpetaImagenes, nombreImagenGuardada));
            }
            catch (IOException)
            {
                BorrarImagenSiExiste(nombreImagenGuardada);
                await Respuestas.EnviarErrorAsync(
                    stream, cmd, "No se pudo guardar la imagen.");
                return;
            }
            catch (UnauthorizedAccessException)
            {
                BorrarImagenSiExiste(nombreImagenGuardada);
                await Respuestas.EnviarErrorAsync(
                    stream, cmd, "No hay permiso para guardar la imagen.");
                return;
            }
        }

        modelo.NombreImagen = nombreImagenGuardada;

        ModeloVehiculo? creado = await DbContext.Instance.AgregarModeloVehiculoAsync(
            modelo, sesion.NombreUsuario!);

        if (creado == null)
        {
            BorrarImagenSiExiste(nombreImagenGuardada);
            await Respuestas.EnviarErrorAsync(
                stream, cmd, "Ya existe un modelo con ese nombre.");
            return;
        }

        await eventos.PublicarAsync(TopologiaEventos.ModeloAlta, new DatosModelo(creado.Id), DateTimeOffset.UtcNow);
        await Respuestas.EnviarOkAsync(
            stream, cmd, Encoding.UTF8.GetBytes(creado.Serialize()));
    }

    // Sin payload. Respuesta: modelos serializados, uno por línea
    private static async Task ManejarListarVehiculosAsync(NetworkStream stream, short cmd)
    {
        string listado = await DbContext.Instance.ObtenerListadoVehiculosAsync();
        await Respuestas.EnviarOkAsync(stream, cmd, Encoding.UTF8.GetBytes(listado));
    }
    
    
    // El usuario solicitante es el de la sesión, nunca viaja en el payload.
    // Payload: [4 bytes largo metadata][Id|Descripcion|Precio|Fecha|Stock|NombreImagen][imagen]
    private static async Task ManejarModificarVehiculoAsync(
        NetworkStream stream, short cmd, byte[] metadataBytes, string? temporal,
        SesionCliente sesion, PublicadorEventos eventos)
    {
        string metadata = Encoding.UTF8.GetString(metadataBytes);
        string[] partes = metadata.Split(ProtocolConstants.SEPARATOR);

        if (partes.Length != CANTIDAD_CAMPOS_MODIFICAR_VEHICULO)
        {
            throw new FormatException(
                $"Se esperaban {CANTIDAD_CAMPOS_MODIFICAR_VEHICULO} campos.");
        }

        int idModelo = int.Parse(partes[0], CultureInfo.InvariantCulture);
        string descripcion = partes[1];
        decimal precio = decimal.Parse(partes[2], CultureInfo.InvariantCulture);
        DateTime fechaEntrega = DateTime.Parse(
            partes[3], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        int nuevoStock = int.Parse(partes[4], CultureInfo.InvariantCulture);
        string nombreImagenRecibido = partes[5];

        if (temporal == null && nombreImagenRecibido.Length > 0)
        {
            throw new FormatException("Se indicó una imagen sin enviar sus bytes.");
        }

        if (temporal != null &&
            string.IsNullOrWhiteSpace(nombreImagenRecibido))
        {
            throw new FormatException("Falta el nombre de la imagen enviada.");
        }

        string? errorPrevio = await DbContext.Instance.ObtenerErrorModificacionModeloVehiculoAsync(
            idModelo,
            descripcion,
            precio,
            nuevoStock,
            sesion.NombreUsuario!);

        if (errorPrevio != null)
        {
            await Respuestas.EnviarErrorAsync(stream, cmd, errorPrevio);
            return;
        }

        string nombreImagenNueva = string.Empty;

        if (temporal != null)
        {
            string extension = Path.GetExtension(nombreImagenRecibido)
                .ToLowerInvariant();

            if (extension != ".jpg" &&
                extension != ".jpeg" &&
                extension != ".png")
            {
                throw new FormatException("La imagen debe ser JPG o PNG.");
            }

            // El servidor elige el nombre: no usa una ruta enviada por el cliente.
            nombreImagenNueva = Guid.NewGuid().ToString("N") + extension;

            string carpeta = _carpetaImagenes;
            string ruta = Path.Combine(carpeta, nombreImagenNueva);

            try
            {
                Directory.CreateDirectory(carpeta);
                File.Move(Path.Combine(carpeta, temporal), ruta);
            }
            catch (IOException)
            {
                BorrarImagenSiExiste(nombreImagenNueva);
                await Respuestas.EnviarErrorAsync(
                    stream, cmd, "No se pudo guardar la nueva imagen.");
                return;
            }
            catch (UnauthorizedAccessException)
            {
                BorrarImagenSiExiste(nombreImagenNueva);
                await Respuestas.EnviarErrorAsync(
                    stream, cmd, "No hay permiso para guardar la nueva imagen.");
                return;
            }
        }

        Resultado<string?> modificacion = await DbContext.Instance.ModificarModeloVehiculoAsync(
            idModelo,
            descripcion,
            precio,
            fechaEntrega,
            nuevoStock,
            nombreImagenNueva,
            sesion.NombreUsuario!);

        if (!modificacion.Ok)
        {
            // La imagen se había preparado, pero el modelo no fue modificado.
            BorrarImagenSiExiste(nombreImagenNueva);
            await Respuestas.EnviarErrorAsync(stream, cmd, modificacion.Error);
            return;
        }

        await eventos.PublicarAsync(TopologiaEventos.ModeloActualizado, new DatosModelo(idModelo), DateTimeOffset.UtcNow);

        // Solo hay imagen anterior para borrar cuando se reemplazó por otra.
        if (!BorrarImagenSiExiste(modificacion.Valor))
        {
            await Respuestas.EnviarErrorAsync(
                stream,
                cmd,
                "El modelo se modificó, pero no se pudo borrar su imagen anterior.");
            return;
        }

        await Respuestas.EnviarOkAsync(stream, cmd, Array.Empty<byte>());
    }

    private static bool BorrarImagenSiExiste(string? nombreImagen)
    {
        if (string.IsNullOrWhiteSpace(nombreImagen))
        {
            return true;
        }

        string carpeta = _carpetaImagenes;
        string ruta = Path.Combine(carpeta, Path.GetFileName(nombreImagen));

        try
        {
            File.Delete(ruta);
            return true;
        }
        catch (IOException ex)
        {
            Console.WriteLine(
                $"No se pudo borrar la imagen '{nombreImagen}': {ex.Message}");
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.WriteLine(
                $"No hay permiso para borrar la imagen '{nombreImagen}': {ex.Message}");
            return false;
        }
    }
    
    // Payload: IdModelo. El usuario solicitante es el de la sesión, nunca viaja en el payload.
    private static async Task ManejarEliminarVehiculoAsync(
        NetworkStream stream, short cmd, byte[] data, SesionCliente sesion, PublicadorEventos eventos)
    {
        int idModelo = int.Parse(Encoding.UTF8.GetString(data), CultureInfo.InvariantCulture);
        string usuarioSolicitante = sesion.NombreUsuario!;

        Resultado<string?> eliminacion = await DbContext.Instance.EliminarModeloVehiculoAsync(
            idModelo, usuarioSolicitante);

        if (!eliminacion.Ok)
        {
            await Respuestas.EnviarErrorAsync(stream, cmd, eliminacion.Error);
            return;
        }

        await eventos.PublicarAsync(TopologiaEventos.ModeloEliminado, new DatosModelo(idModelo), DateTimeOffset.UtcNow);

        //borra imagen y contempla si no se pudo borrar
        if (!BorrarImagenSiExiste(eliminacion.Valor))
        {
            await Respuestas.EnviarErrorAsync(
                stream,
                cmd,
                "El modelo se eliminó, pero no se pudo borrar su imagen del servidor.");
            return;
        }

        await Respuestas.EnviarOkAsync(stream, cmd, Array.Empty<byte>());
    }
    
    private static async Task ManejarHistorialAsync(
        NetworkStream stream, short cmd, SesionCliente sesion)
    {
        string historial = await DbContext.Instance
            .ObtenerHistorialDeUsuarioAsync(sesion.NombreUsuario!);

        await Respuestas.EnviarOkAsync(
            stream, cmd, Encoding.UTF8.GetBytes(historial));
    }
    
    private static async Task ManejarDescargarImagenAsync(
        NetworkStream stream, short cmd, byte[] data)
    {
        int idModelo = int.Parse(
            Encoding.UTF8.GetString(data),
            CultureInfo.InvariantCulture);

        string? nombreImagen = await DbContext.Instance
            .ObtenerNombreImagenDeModeloAsync(idModelo);

        if (nombreImagen == null)
        {
            await Respuestas.EnviarErrorAsync(
                stream, cmd, "El modelo de vehículo no existe.");
            return;
        }

        if (string.IsNullOrWhiteSpace(nombreImagen))
        {
            await Respuestas.EnviarErrorAsync(
                stream, cmd, "Este vehículo no tiene imagen.");
            return;
        }

        string nombreSeguro = Path.GetFileName(nombreImagen) ?? string.Empty;

        if (nombreSeguro.Length == 0)
        {
            await Respuestas.EnviarErrorAsync(
                stream, cmd, "El nombre de la imagen no es válido.");
            return;
        }

        string ruta = Path.Combine(_carpetaImagenes, nombreSeguro);

        bool respuestaIniciada = false;
        try
        {
            FileInfo archivo = new FileInfo(ruta);

            if (!archivo.Exists)
            {
                await Respuestas.EnviarErrorAsync(
                    stream, cmd, "La imagen no está disponible en el servidor.");
                return;
            }

            byte[] nombreBytes = Encoding.UTF8.GetBytes(nombreSeguro);

            // Tres bytes corresponden al prefijo "OK|" de la respuesta.
            int maximoImagen = ProtocolConstants.MAX_DATA_LENGTH
                - 3 - sizeof(int) - nombreBytes.Length;

            await using FileStream imagen = new FileStream(ruta, FileMode.Open,
                FileAccess.Read, FileShare.Read, StreamTransfer.BLOCK_SIZE, useAsync: true);

            if (imagen.Length == 0 || imagen.Length > maximoImagen)
            {
                await Respuestas.EnviarErrorAsync(
                    stream, cmd, "La imagen está vacía o supera el tamaño permitido.");
                return;
            }

            byte[] prefijo = Encoding.UTF8.GetBytes("OK|");
            byte[] largoNombre = BitConverter.GetBytes(nombreBytes.Length);
            long largoDatos = prefijo.Length + largoNombre.Length + nombreBytes.Length + imagen.Length;

            // Mismos bytes de respuesta; la foto se lee del disco por bloques.
            respuestaIniciada = true;
            await Frame.SendHeaderAsync(stream, ProtocolConstants.RES, cmd, largoDatos);
            var helper = new NetworkDataHelper(stream);
            await helper.SendAsync(prefijo);
            await helper.SendAsync(largoNombre);
            await helper.SendAsync(nombreBytes);
            await StreamTransfer.CopyExactlyAsync(imagen, stream, imagen.Length);
        }
        catch (IOException ex)
        {
            if (respuestaIniciada)
                throw; // Ya salió LARGO: no se puede enviar ER sin corromper la trama.
            Console.WriteLine($"No se pudo leer la imagen: {ex.Message}");
            await Respuestas.EnviarErrorAsync(
                stream, cmd, "No se pudo leer la imagen.");
        }
        catch (UnauthorizedAccessException ex)
        {
            if (respuestaIniciada)
                throw;
            Console.WriteLine($"Sin permiso para leer la imagen: {ex.Message}");
            await Respuestas.EnviarErrorAsync(
                stream, cmd, "No se pudo leer la imagen.");
        }
    }
}
