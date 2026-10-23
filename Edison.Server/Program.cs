using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Edison.Network;
using Edison.Network.Entities;
using Edison.Server.Modulos;

namespace Edison.Server;

class Server
{
    private const int PUERTO_MINIMO = 1;
    private const int TIEMPO_RESERVA_SEGUNDOS_MINIMO = 1;
    private const int TIEMPO_ENTRE_CICLOS_MS = 1000;
    private const int CANTIDAD_CAMPOS_MODIFICAR_VEHICULO = 6;

    // Banderas de control de los bucles del servidor (SR4): permiten un cierre controlado
    // en vez de bucles while (true) que solo terminan matando el proceso. volatile porque se
    // escriben desde el hilo de consola y se leen desde el hilo principal y el del timer (S12).
    private static volatile bool _servidorActivo = true;
    private static volatile bool _ejecutandoTimer = true;

    // Sockets de clientes actualmente conectados, para poder cerrarlos al apagar el servidor (S12).
    // Protegidos por su propio lock, separado del semáforo de DbContext.
    private static readonly object _clientesLock = new object();
    private static readonly List<Socket> _clientesConectados = new List<Socket>();

    static void Main(string[] args)
    {
        IPEndPoint localEndPoint;
        int tiempoReservaSegundos;

        // Configuración con SettingsManager (S14), sin valores por defecto silenciosos: si falta una
        // clave o un valor es inválido, el servidor avisa qué corregir y no llega a levantar el socket.
        try
        {
            IPAddress ip = LeerIpConfig(ConfigKeys.ServerIp);
            int puerto = LeerEnteroConfig(ConfigKeys.ServerPort, PUERTO_MINIMO, IPEndPoint.MaxPort);
            tiempoReservaSegundos =
                LeerEnteroConfig(ConfigKeys.TiempoReservaSegundos, TIEMPO_RESERVA_SEGUNDOS_MINIMO, int.MaxValue);

            localEndPoint = new IPEndPoint(ip, puerto);
        }
        catch (ConfigurationErrorsException ex)
        {
            Console.WriteLine($"Error de configuración, el servidor no se inicia: {ex.Message}");
            return;
        }

        Socket serverSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        // Un puerto ocupado o una IP que no es de esta máquina son errores de configuración: se avisa
        // qué revisar y se termina sin arrancar los hilos, en vez de caer con una excepción sin atrapar.
        try
        {
            serverSocket.Bind(localEndPoint);
            
            if (!LimpiarImagenesDelServidor())
            {
                Console.WriteLine(
                    "No se pudieron limpiar las imágenes de la ejecución anterior. " +
                    "El servidor no se inicia.");
                serverSocket.Close();
                return;
            }
            
            Console.WriteLine($"Servidor asociado a: {localEndPoint.Address}:{localEndPoint.Port}");

            serverSocket.Listen(10);
            Console.WriteLine($"Escuchando en puerto: {localEndPoint.Port}");
        }
        catch (SocketException ex)
        {
            Console.WriteLine(
                $"No se pudo escuchar en {localEndPoint.Address}:{localEndPoint.Port}: {ex.Message.TrimEnd('.')}. " +
                $"Revisá {ConfigKeys.ServerIp} y {ConfigKeys.ServerPort} en el .config.");
            serverSocket.Close();
            return;
        }

        // Hilo de fondo que resuelve reservas Pendientes (CR5). Se despierta cada segundo para
        // detectar con precisión de 1 s las reservas que ya cumplieron 'tiempoReservaSegundos'
        // desde su FechaSolicitud, en vez de dormir todo ese tiempo de una vez.
        TimeSpan tiempoResolucion = TimeSpan.FromSeconds(tiempoReservaSegundos);

        Thread timerThread = new Thread(() =>
        {
            while (_ejecutandoTimer)
            {
                try
                {
                    DbContext.Instance.ProcesarReservasPendientesAsync(tiempoResolucion)
                        .GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error procesando reservas pendientes: {ex.Message}");
                }

                Thread.Sleep(TIEMPO_ENTRE_CICLOS_MS);
            }
        });
        timerThread.IsBackground = true;
        timerThread.Start();

        // Hilo de consola que permite un cierre controlado del servidor (SR4)
        Thread consolaThread = new Thread(() => EscucharApagado(serverSocket));
        consolaThread.IsBackground = true;
        consolaThread.Start();
        
        List<Thread> hilosClientes = new List<Thread>();

        while (_servidorActivo)
        {
            try
            {
                // acción bloqueante, no va a hacer nada de acá abajo hasta que llegue conexión
                Socket clientSocket = serverSocket.Accept();

                if (RegistrarCliente(clientSocket))
                {
                    hilosClientes.RemoveAll(hilo => !hilo.IsAlive);

                    Thread hiloCliente = new Thread(() => HandleClient(clientSocket));
                    hilosClientes.Add(hiloCliente);
                    hiloCliente.Start();
                }
                else
                {
                    // El servidor ya empezó a apagarse justo cuando llegó esta conexión
                    NetworkHelper.CerrarSocket(clientSocket);
                }
            }
            catch (SocketException)
            {
                // El socket de escucha se cerró desde EscucharApagado para desbloquear el Accept()
            }
            catch (ObjectDisposedException)
            {
                // Mismo caso: el socket ya fue liberado como parte del apagado controlado
            }
        }

        // No limpiamos mientras algún cliente todavía pueda estar guardando una imagen.
        foreach (Thread hiloCliente in hilosClientes)
        {
            hiloCliente.Join();
        }

        timerThread.Join();

        if (!LimpiarImagenesDelServidor())
        {
            Console.WriteLine(
                "Advertencia: quedaron imágenes que no se pudieron borrar.");
        }

        Console.WriteLine("Servidor detenido.");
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

    // Espera un comando por consola para apagar el servidor de forma controlada (SR4):
    // corta las banderas de los bucles, cierra el socket de escucha para desbloquear el Accept()
    // y cierra los sockets de los clientes conectados para desbloquear sus Receive (S12).
    private static void EscucharApagado(Socket serverSocket)
    {
        Console.WriteLine("Escriba 'q' y presione Enter para apagar el servidor.");
        bool escuchandoConsola = true;

        while (escuchandoConsola)
        {
            string? comando = Console.ReadLine();

            if (comando == null)
            {
                // Consola cerrada (por ejemplo, entrada redirigida que llegó a su fin): este hilo
                // no tiene más nada que escuchar, pero el servidor sigue corriendo.
                escuchandoConsola = false;
            }
            else if (comando.Trim().Equals("q", StringComparison.OrdinalIgnoreCase))
            {
                escuchandoConsola = false;
                _servidorActivo = false;
                _ejecutandoTimer = false;
                serverSocket.Close();
                CerrarClientesConectados();
            }
        }
    }

    // Agrega el socket a la lista de clientes conectados. Devuelve false (sin agregarlo) si el
    // servidor ya empezó a apagarse, para que el llamador lo cierre sin llegar a atenderlo.
    private static bool RegistrarCliente(Socket clientSocket)
    {
        lock (_clientesLock)
        {
            if (!_servidorActivo)
            {
                return false;
            }

            _clientesConectados.Add(clientSocket);
            return true;
        }
    }

    private static void QuitarCliente(Socket clientSocket)
    {
        lock (_clientesLock)
        {
            _clientesConectados.Remove(clientSocket);
        }
    }

    // Copia la lista dentro del lock y cierra cada socket afuera: cerrar un socket puede tardar
    // (Shutdown negocia con el otro extremo) y no hay razón para tener el lock tomado mientras tanto.
    private static void CerrarClientesConectados()
    {
        List<Socket> clientes;

        lock (_clientesLock)
        {
            clientes = new List<Socket>(_clientesConectados);
        }

        foreach (Socket cliente in clientes)
        {
            NetworkHelper.CerrarSocket(cliente);
        }
    }

    public static void HandleClient(Socket clientSocket)
    {
        Console.WriteLine("Cliente conectado.");
        bool conectado = true;

        // Una sesión por conexión, confinada a este hilo (ver SesionCliente): muere con la conexión,
        // así que cerrar el cliente con la X no deja ninguna sesión colgada en el servidor.
        SesionCliente sesion = new SesionCliente();

        // Un solo stream por conexión; ownsSocket: false porque el socket lo sigue cerrando el
        // finally de abajo (y CerrarClientesConectados al apagar). Se crea dentro del try: si el
        // servidor se apagó antes de que arranque este hilo, el constructor lanza sobre el socket
        // ya cerrado y tiene que caer en los catch en vez de tirar abajo el proceso.
        NetworkStream? stream = null;

        try
        {
            while (conectado)
            {
                try
                {
                    stream ??= new NetworkStream(clientSocket, ownsSocket: false);

                    // Puente temporal: se reemplaza por await cuando el servidor pase a async.
                    Frame requestFrame = Frame.ReceiveAsync(stream).GetAwaiter().GetResult();
                    ProcesarComando(clientSocket, requestFrame, sesion);
                }
                catch (SocketException ex)
                {
                    Console.WriteLine(_servidorActivo
                        ? $"Cliente desconectado: {ex.Message}"
                        : "Conexión cerrada por apagado del servidor.");
                    conectado = false;
                }
                catch (ObjectDisposedException)
                {
                    Console.WriteLine(_servidorActivo
                        ? "Error inesperado: el socket ya estaba liberado."
                        : "Conexión cerrada por apagado del servidor.");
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
        finally
        {
            stream?.Dispose();
            QuitarCliente(clientSocket);
            NetworkHelper.CerrarSocket(clientSocket);
        }
    }

    private static void ProcesarComando(Socket clientSocket, Frame requestFrame, SesionCliente sesion)
    {
        short cmd = requestFrame.Cmd;

        // Solo login y registro se aceptan sin sesión (CR1). Se chequea acá, una sola vez, para que
        // ningún handler pueda olvidarse de hacerlo y para que todos tomen el usuario de la sesión.
        if (cmd != ProtocolConstants.CMD_LOGIN &&
            cmd != ProtocolConstants.CMD_REGISTRO_USUARIO &&
            !sesion.EstaAutenticada)
        {
            Respuestas.EnviarError(clientSocket, cmd, "Debe iniciar sesión.");
            return;
        }

        // Datos de negocio mal formados (campos faltantes, números o fechas inválidas) responden ER
        // y la conexión sigue abierta: la trama en sí es válida, solo el contenido no lo es.
        // SocketException y ProtocolException no se atrapan acá: siguen subiendo y cortan la
        // conexión en HandleClient, igual que cualquier otra excepción no prevista, porque ahí no
        // sabemos en qué estado quedó el stream.
        try
        {
            switch (cmd)
            {
                case ProtocolConstants.CMD_LOGIN:
                    AutenticacionHandlers.ManejarLogin(clientSocket, cmd, requestFrame.Data, sesion);
                    break;

                case ProtocolConstants.CMD_REGISTRO_USUARIO:
                    AutenticacionHandlers.ManejarRegistro(clientSocket, cmd, requestFrame.Data, sesion);
                    break;

                case ProtocolConstants.CMD_LOGOUT:
                    AutenticacionHandlers.ManejarLogout(clientSocket, cmd, requestFrame.Data, sesion);
                    break;

                case ProtocolConstants.CMD_ALTA_VEHICULO:
                    ManejarAltaVehiculo(clientSocket, cmd, requestFrame.Data, sesion);
                    break;

                case ProtocolConstants.CMD_LISTAR_VEHICULOS:
                    ManejarListarVehiculos(clientSocket, cmd);
                    break;

                case ProtocolConstants.CMD_RESERVAR:
                    ReservasHandlers.ManejarReservar(clientSocket, cmd, requestFrame.Data, sesion);
                    break;

                case ProtocolConstants.CMD_CANCELAR_RESERVA:
                    ReservasHandlers.ManejarCancelarReserva(clientSocket, cmd, requestFrame.Data, sesion);
                    break;

                case ProtocolConstants.CMD_MIS_RESERVAS:
                    ReservasHandlers.ManejarMisReservas(clientSocket, cmd, sesion);
                    break;

                case ProtocolConstants.CMD_MODIFICAR_VEHICULO:
                    ManejarModificarVehiculo(clientSocket, cmd, requestFrame.Data, sesion);
                    break;

                case ProtocolConstants.CMD_ELIMINAR_VEHICULO:
                    ManejarEliminarVehiculo(clientSocket, cmd, requestFrame.Data, sesion);
                    break;
                
                case ProtocolConstants.CMD_HISTORIAL:
                    ManejarHistorial(clientSocket, cmd, sesion);
                    break;
                
                case ProtocolConstants.CMD_DESCARGAR_IMAGEN:
                    ManejarDescargarImagen(clientSocket, cmd, requestFrame.Data);
                    break;

                default:
                    Respuestas.EnviarError(clientSocket, cmd, "Comando no soportado.");
                    break;
            }
        }
        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or OverflowException or ArgumentException)
        {
            Console.WriteLine($"Datos inválidos en el pedido (cmd={cmd}): {ex.Message}");
            Respuestas.EnviarError(clientSocket, cmd, "Datos inválidos en el pedido.");
        }
    }

    // Payload: [4 bytes largo de metadata][metadata = ModeloVehiculo.Serialize(), con Id=0 y
    // UnidadesDisponibles=UnidadesReservadas=0 como placeholders][bytes de la imagen]
    private static void ManejarAltaVehiculo(
        Socket clientSocket,
        short cmd,
        byte[] data,
        SesionCliente sesion)
    {
        if (data.Length < sizeof(int))
        {
            throw new FormatException("Falta el largo de la metadata.");
        }

        int largoMetadata = BitConverter.ToInt32(data, 0);

        if (largoMetadata < 0 || largoMetadata > data.Length - sizeof(int))
        {
            throw new FormatException("Largo de metadata inválido.");
        }

        string metadata = Encoding.UTF8.GetString(data, 4, largoMetadata);
        byte[] imagenBytes = data.Skip(4 + largoMetadata).ToArray();

        ModeloVehiculo modelo = ModeloVehiculo.Deserialize(metadata);
        modelo.NombreModelo = modelo.NombreModelo.Trim();

        if (!ValidacionCampos.EsCampoValido(modelo.NombreModelo) ||
            !ValidacionCampos.EsCampoValido(modelo.Descripcion) ||
            modelo.Precio <= 0 ||
            modelo.StockInicial < 0)
        {
            Respuestas.EnviarError(
                clientSocket, cmd, "Los datos del modelo no son válidos.");
            return;
        }

        if (imagenBytes.Length == 0 &&
            !string.IsNullOrWhiteSpace(modelo.NombreImagen))
        {
            Respuestas.EnviarError(
                clientSocket, cmd, "Se indicó una imagen sin enviar su contenido.");
            return;
        }

        if (imagenBytes.Length > 0 &&
            string.IsNullOrWhiteSpace(modelo.NombreImagen))
        {
            Respuestas.EnviarError(
                clientSocket, cmd, "Falta el nombre de la imagen enviada.");
            return;
        }

        string nombreImagenGuardada = string.Empty;

        if (imagenBytes.Length > 0)
        {
            string extension = Path.GetExtension(modelo.NombreImagen)
                .ToLowerInvariant();

            if (extension != ".jpg" &&
                extension != ".jpeg" &&
                extension != ".png")
            {
                Respuestas.EnviarError(
                    clientSocket, cmd, "La imagen debe ser JPG o PNG.");
                return;
            }

            // Usamos únicamente la extensión recibida.
            // El nombre y la ruta del archivo los decide el servidor.
            nombreImagenGuardada = Guid.NewGuid().ToString("N") + extension;

            string carpetaImagenes = Path.Combine(
                AppContext.BaseDirectory, "Imagenes");

            try
            {
                Directory.CreateDirectory(carpetaImagenes);

                File.WriteAllBytes(
                    Path.Combine(carpetaImagenes, nombreImagenGuardada),
                    imagenBytes);
            }
            catch (IOException)
            {
                BorrarImagenSiExiste(nombreImagenGuardada);
                Respuestas.EnviarError(
                    clientSocket, cmd, "No se pudo guardar la imagen.");
                return;
            }
            catch (UnauthorizedAccessException)
            {
                BorrarImagenSiExiste(nombreImagenGuardada);
                Respuestas.EnviarError(
                    clientSocket, cmd, "No hay permiso para guardar la imagen.");
                return;
            }
        }

        modelo.NombreImagen = nombreImagenGuardada;

        ModeloVehiculo? creado = DbContext.Instance.AgregarModeloVehiculoAsync(
            modelo, sesion.NombreUsuario!).GetAwaiter().GetResult();

        if (creado == null)
        {
            BorrarImagenSiExiste(nombreImagenGuardada);
            Respuestas.EnviarError(
                clientSocket, cmd, "Ya existe un modelo con ese nombre.");
            return;
        }

        Respuestas.EnviarOk(
            clientSocket, cmd, Encoding.UTF8.GetBytes(creado.Serialize()));
    }

    // Sin payload. Respuesta: modelos serializados, uno por línea
    private static void ManejarListarVehiculos(Socket clientSocket, short cmd)
    {
        string listado = DbContext.Instance.ObtenerListadoVehiculosAsync()
            .GetAwaiter().GetResult();
        Respuestas.EnviarOk(clientSocket, cmd, Encoding.UTF8.GetBytes(listado));
    }
    
    
    // El usuario solicitante es el de la sesión, nunca viaja en el payload.
    // Payload: [4 bytes largo metadata][Id|Descripcion|Precio|Fecha|Stock|NombreImagen][imagen]
    private static void ManejarModificarVehiculo(
        Socket clientSocket, short cmd, byte[] data, SesionCliente sesion)
    {
        if (data.Length < 4)
        {
            throw new FormatException("Falta el largo de la metadata.");
        }

        int largoMetadata = BitConverter.ToInt32(data, 0);

        if (largoMetadata < 0 || largoMetadata > data.Length - 4)
        {
            throw new FormatException("Largo de metadata inválido.");
        }

        string metadata = Encoding.UTF8.GetString(data, 4, largoMetadata);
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

        byte[] imagenBytes = data.Skip(4 + largoMetadata).ToArray();

        if (imagenBytes.Length == 0 && nombreImagenRecibido.Length > 0)
        {
            throw new FormatException("Se indicó una imagen sin enviar sus bytes.");
        }

        if (imagenBytes.Length > 0 &&
            string.IsNullOrWhiteSpace(nombreImagenRecibido))
        {
            throw new FormatException("Falta el nombre de la imagen enviada.");
        }

        string? errorPrevio = DbContext.Instance.ObtenerErrorModificacionModeloVehiculoAsync(
            idModelo,
            descripcion,
            precio,
            nuevoStock,
            sesion.NombreUsuario!).GetAwaiter().GetResult();

        if (errorPrevio != null)
        {
            Respuestas.EnviarError(clientSocket, cmd, errorPrevio);
            return;
        }

        string nombreImagenNueva = string.Empty;

        if (imagenBytes.Length > 0)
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

            string carpeta = Path.Combine(AppContext.BaseDirectory, "Imagenes");
            string ruta = Path.Combine(carpeta, nombreImagenNueva);

            try
            {
                Directory.CreateDirectory(carpeta);
                File.WriteAllBytes(ruta, imagenBytes);
            }
            catch (IOException)
            {
                BorrarImagenSiExiste(nombreImagenNueva);
                Respuestas.EnviarError(
                    clientSocket, cmd, "No se pudo guardar la nueva imagen.");
                return;
            }
            catch (UnauthorizedAccessException)
            {
                BorrarImagenSiExiste(nombreImagenNueva);
                Respuestas.EnviarError(
                    clientSocket, cmd, "No hay permiso para guardar la nueva imagen.");
                return;
            }
        }

        Resultado<string?> modificacion = DbContext.Instance.ModificarModeloVehiculoAsync(
            idModelo,
            descripcion,
            precio,
            fechaEntrega,
            nuevoStock,
            nombreImagenNueva,
            sesion.NombreUsuario!).GetAwaiter().GetResult();

        if (!modificacion.Ok)
        {
            // La imagen se había preparado, pero el modelo no fue modificado.
            BorrarImagenSiExiste(nombreImagenNueva);
            Respuestas.EnviarError(clientSocket, cmd, modificacion.Error);
            return;
        }

        // Solo hay imagen anterior para borrar cuando se reemplazó por otra.
        if (!BorrarImagenSiExiste(modificacion.Valor))
        {
            Respuestas.EnviarError(
                clientSocket,
                cmd,
                "El modelo se modificó, pero no se pudo borrar su imagen anterior.");
            return;
        }

        Respuestas.EnviarOk(clientSocket, cmd, Array.Empty<byte>());
    }

    private static bool BorrarImagenSiExiste(string? nombreImagen)
    {
        if (string.IsNullOrWhiteSpace(nombreImagen))
        {
            return true;
        }

        string carpeta = Path.Combine(AppContext.BaseDirectory, "Imagenes");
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
    
    private static bool LimpiarImagenesDelServidor()
    {
        string carpeta = Path.Combine(AppContext.BaseDirectory, "Imagenes");

        if (!Directory.Exists(carpeta))
        {
            return true;
        }

        bool limpiezaCompleta = true;

        try
        {
            foreach (string ruta in Directory.EnumerateFiles(carpeta))
            {
                string extension = Path.GetExtension(ruta).ToLowerInvariant();

                if (extension != ".jpg" &&
                    extension != ".jpeg" &&
                    extension != ".png")
                {
                    continue;
                }

                if (!BorrarImagenSiExiste(Path.GetFileName(ruta)))
                {
                    limpiezaCompleta = false;
                }
            }
        }
        catch (IOException ex)
        {
            Console.WriteLine($"No se pudo recorrer la carpeta Imagenes: {ex.Message}");
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.WriteLine($"Sin permiso para recorrer Imagenes: {ex.Message}");
            return false;
        }

        return limpiezaCompleta;
    }

    // Payload: IdModelo. El usuario solicitante es el de la sesión, nunca viaja en el payload.
    private static void ManejarEliminarVehiculo(Socket clientSocket, short cmd, byte[] data, SesionCliente sesion)
    {
        int idModelo = int.Parse(Encoding.UTF8.GetString(data), CultureInfo.InvariantCulture);
        string usuarioSolicitante = sesion.NombreUsuario!;

        Resultado<string?> eliminacion = DbContext.Instance.EliminarModeloVehiculoAsync(
            idModelo, usuarioSolicitante).GetAwaiter().GetResult();

        if (!eliminacion.Ok)
        {
            Respuestas.EnviarError(clientSocket, cmd, eliminacion.Error);
            return;
        }

        //borra imagen y contempla si no se pudo borrar
        if (!BorrarImagenSiExiste(eliminacion.Valor))
        {
            Respuestas.EnviarError(
                clientSocket,
                cmd,
                "El modelo se eliminó, pero no se pudo borrar su imagen del servidor.");
            return;
        }

        Respuestas.EnviarOk(clientSocket, cmd, Array.Empty<byte>());
    }
    
    private static void ManejarHistorial(
        Socket clientSocket, short cmd, SesionCliente sesion)
    {
        string historial = DbContext.Instance
            .ObtenerHistorialDeUsuarioAsync(sesion.NombreUsuario!)
            .GetAwaiter().GetResult();

        Respuestas.EnviarOk(
            clientSocket, cmd, Encoding.UTF8.GetBytes(historial));
    }
    
    private static void ManejarDescargarImagen(
        Socket clientSocket, short cmd, byte[] data)
    {
        int idModelo = int.Parse(
            Encoding.UTF8.GetString(data),
            CultureInfo.InvariantCulture);

        string? nombreImagen = DbContext.Instance
            .ObtenerNombreImagenDeModeloAsync(idModelo)
            .GetAwaiter().GetResult();

        if (nombreImagen == null)
        {
            Respuestas.EnviarError(
                clientSocket, cmd, "El modelo de vehículo no existe.");
            return;
        }

        if (string.IsNullOrWhiteSpace(nombreImagen))
        {
            Respuestas.EnviarError(
                clientSocket, cmd, "Este vehículo no tiene imagen.");
            return;
        }

        string nombreSeguro = Path.GetFileName(nombreImagen) ?? string.Empty;

        if (nombreSeguro.Length == 0)
        {
            Respuestas.EnviarError(
                clientSocket, cmd, "El nombre de la imagen no es válido.");
            return;
        }

        string ruta = Path.Combine(
            AppContext.BaseDirectory, "Imagenes", nombreSeguro);

        try
        {
            FileInfo archivo = new FileInfo(ruta);

            if (!archivo.Exists)
            {
                Respuestas.EnviarError(
                    clientSocket, cmd, "La imagen no está disponible en el servidor.");
                return;
            }

            byte[] nombreBytes = Encoding.UTF8.GetBytes(nombreSeguro);

            // Tres bytes corresponden al prefijo "OK|" de la respuesta.
            int maximoImagen = ProtocolConstants.MAX_DATA_LENGTH
                - 3 - sizeof(int) - nombreBytes.Length;

            if (archivo.Length > maximoImagen)
            {
                Respuestas.EnviarError(
                    clientSocket, cmd, "La imagen supera el tamaño permitido.");
                return;
            }

            byte[] imagenBytes = File.ReadAllBytes(ruta);

            if (imagenBytes.Length > maximoImagen)
            {
                Respuestas.EnviarError(
                    clientSocket, cmd, "La imagen supera el tamaño permitido.");
                return;
            }

            byte[] largoNombre = BitConverter.GetBytes(nombreBytes.Length);
            byte[] respuesta = new byte[
                largoNombre.Length + nombreBytes.Length + imagenBytes.Length];

            largoNombre.CopyTo(respuesta, 0);
            nombreBytes.CopyTo(respuesta, largoNombre.Length);
            imagenBytes.CopyTo(
                respuesta, largoNombre.Length + nombreBytes.Length);

            Respuestas.EnviarOk(clientSocket, cmd, respuesta);
        }
        catch (IOException ex)
        {
            Console.WriteLine($"No se pudo leer la imagen: {ex.Message}");
            Respuestas.EnviarError(
                clientSocket, cmd, "No se pudo leer la imagen.");
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.WriteLine($"Sin permiso para leer la imagen: {ex.Message}");
            Respuestas.EnviarError(
                clientSocket, cmd, "No se pudo leer la imagen.");
        }
    }
}
