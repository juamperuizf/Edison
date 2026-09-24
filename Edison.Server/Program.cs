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

namespace Edison.Server;

class Server
{
    private const string IP_POR_DEFECTO = "127.0.0.1";
    private const int PUERTO_POR_DEFECTO = 8000;
    private const int TIEMPO_RESERVA_SEGUNDOS_POR_DEFECTO = 10;
    private const int TIEMPO_ENTRE_CICLOS_MS = 1000;

    // Banderas de control de los bucles del servidor (SR4): permiten un cierre controlado
    // en vez de bucles while (true) que solo terminan matando el proceso. volatile porque se
    // escriben desde el hilo de consola y se leen desde el hilo principal y el del timer (S12).
    private static volatile bool _servidorActivo = true;
    private static volatile bool _ejecutandoTimer = true;

    // Sockets de clientes actualmente conectados, para poder cerrarlos al apagar el servidor (S12).
    // Protegidos por su propio lock, separado de _padlock (que es de DbContext).
    private static readonly object _clientesLock = new object();
    private static readonly List<Socket> _clientesConectados = new List<Socket>();

    static void Main(string[] args)
    {
        string ip = ConfigurationManager.AppSettings["IP"] ?? IP_POR_DEFECTO;

        int puerto = int.TryParse(ConfigurationManager.AppSettings["Puerto"], out int puertoConfig)
            ? puertoConfig
            : PUERTO_POR_DEFECTO;

        int tiempoReservaSegundos =
            int.TryParse(ConfigurationManager.AppSettings["TiempoReservaSegundos"], out int tiempoConfig) &&
            tiempoConfig > 0
                ? tiempoConfig
                : TIEMPO_RESERVA_SEGUNDOS_POR_DEFECTO;

        IPEndPoint localEndPoint = new IPEndPoint(IPAddress.Parse(ip), puerto);
        Socket serverSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        serverSocket.Bind(localEndPoint);
        Console.WriteLine($"Servidor asociado a: {localEndPoint.Address}:{localEndPoint.Port}");

        serverSocket.Listen(10);
        Console.WriteLine($"Escuchando en puerto: {localEndPoint.Port}");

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
                    DbContext.Instance.ProcesarReservasPendientes(tiempoResolucion);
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

        while (_servidorActivo)
        {
            try
            {
                // acción bloqueante, no va a hacer nada de acá abajo hasta que llegue conexión
                Socket clientSocket = serverSocket.Accept();

                if (RegistrarCliente(clientSocket))
                {
                    new Thread(() => HandleClient(clientSocket)).Start();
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

        Console.WriteLine("Servidor detenido.");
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
        Console.WriteLine($"Cliente conectado desde: {clientSocket.RemoteEndPoint}");
        bool conectado = true;

        try
        {
            while (conectado)
            {
                try
                {
                    Frame requestFrame = Frame.Receive(clientSocket);
                    ProcesarComando(clientSocket, requestFrame);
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
            QuitarCliente(clientSocket);
            NetworkHelper.CerrarSocket(clientSocket);
        }
    }

    private static void ProcesarComando(Socket clientSocket, Frame requestFrame)
    {
        short cmd = requestFrame.Cmd;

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
                    ManejarLogin(clientSocket, cmd, requestFrame.Data);
                    break;

                case ProtocolConstants.CMD_REGISTRO_USUARIO:
                    ManejarRegistro(clientSocket, cmd, requestFrame.Data);
                    break;

                case ProtocolConstants.CMD_ALTA_VEHICULO:
                    ManejarAltaVehiculo(clientSocket, cmd, requestFrame.Data);
                    break;

                case ProtocolConstants.CMD_LISTAR_VEHICULOS:
                    ManejarListarVehiculos(clientSocket, cmd);
                    break;

                case ProtocolConstants.CMD_RESERVAR:
                    ManejarReservar(clientSocket, cmd, requestFrame.Data);
                    break;

                case ProtocolConstants.CMD_MODIFICAR_VEHICULO:
                    ManejarModificarVehiculo(clientSocket, cmd, requestFrame.Data);
                    break;

                case ProtocolConstants.CMD_ELIMINAR_VEHICULO:
                    ManejarEliminarVehiculo(clientSocket, cmd, requestFrame.Data);
                    break;

                default:
                    EnviarError(clientSocket, cmd, "Comando no soportado.");
                    break;
            }
        }
        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or OverflowException or ArgumentException)
        {
            Console.WriteLine($"Datos inválidos en el pedido (cmd={cmd}): {ex.Message}");
            EnviarError(clientSocket, cmd, "Datos inválidos en el pedido.");
        }
    }

    // Payload: NombreUsuario|Contrasena
    private static void ManejarLogin(Socket clientSocket, short cmd, byte[] data)
    {
        string[] partes = Encoding.UTF8.GetString(data).Split('|');
        string nombreUsuario = partes[0];
        string contrasena = partes.Length > 1 ? partes[1] : string.Empty;

        Usuario? usuario = DbContext.Instance.ValidarLogin(nombreUsuario, contrasena);

        if (usuario != null)
        {
            EnviarOk(clientSocket, cmd, Encoding.UTF8.GetBytes(usuario.Serialize()));
        }
        else
        {
            EnviarError(clientSocket, cmd, "Usuario o contraseña incorrectos.");
        }
    }

    // Payload: NombreUsuario|Contrasena|EsAdministrador (formato de Usuario.Serialize())
    private static void ManejarRegistro(Socket clientSocket, short cmd, byte[] data)
    {
        Usuario nuevoUsuario = Usuario.Deserialize(Encoding.UTF8.GetString(data));
        bool registrado = DbContext.Instance.RegistrarUsuario(nuevoUsuario);

        if (registrado)
        {
            EnviarOk(clientSocket, cmd, Array.Empty<byte>());
        }
        else
        {
            EnviarError(clientSocket, cmd, "El nombre de usuario ya existe.");
        }
    }

    // Payload: [4 bytes largo de metadata][metadata = ModeloVehiculo.Serialize(), con Id=0 y
    // UnidadesDisponibles=UnidadesReservadas=0 como placeholders][bytes de la imagen]
    private static void ManejarAltaVehiculo(Socket clientSocket, short cmd, byte[] data)
    {
        int largoMetadata = BitConverter.ToInt32(data, 0);
        string metadata = Encoding.UTF8.GetString(data, 4, largoMetadata);
        byte[] imagenBytes = data.Skip(4 + largoMetadata).ToArray();

        ModeloVehiculo modelo = ModeloVehiculo.Deserialize(metadata);
        modelo = DbContext.Instance.AgregarModeloVehiculo(modelo);

        if (imagenBytes.Length > 0 && !string.IsNullOrWhiteSpace(modelo.NombreImagen))
        {
            string carpetaImagenes = Path.Combine(AppContext.BaseDirectory, "Imagenes");
            Directory.CreateDirectory(carpetaImagenes);
            File.WriteAllBytes(Path.Combine(carpetaImagenes, modelo.NombreImagen), imagenBytes);
        }

        EnviarOk(clientSocket, cmd, Encoding.UTF8.GetBytes(modelo.Serialize()));
    }

    // Sin payload. Respuesta: modelos serializados, uno por línea
    private static void ManejarListarVehiculos(Socket clientSocket, short cmd)
    {
        string listado = DbContext.Instance.ObtenerListadoVehiculos();
        EnviarOk(clientSocket, cmd, Encoding.UTF8.GetBytes(listado));
    }

    // Payload: NombreUsuario|IdModeloVehiculo
    private static void ManejarReservar(Socket clientSocket, short cmd, byte[] data)
    {
        string[] partes = Encoding.UTF8.GetString(data).Split('|');
        string nombreUsuario = partes[0];
        int idModelo = int.Parse(partes[1]);

        Reserva? reserva = DbContext.Instance.Reservar(nombreUsuario, idModelo, out string mensajeError);

        if (reserva != null)
        {
            EnviarOk(clientSocket, cmd, Encoding.UTF8.GetBytes(reserva.Serialize()));
        }
        else
        {
            EnviarError(clientSocket, cmd, mensajeError);
        }
    }

    // Payload: IdModelo|Descripcion|Precio|FechaEntregaPrometida|NuevoStock|NombreImagenNueva|UsuarioSolicitante
    private static void ManejarModificarVehiculo(Socket clientSocket, short cmd, byte[] data)
    {
        string[] partes = Encoding.UTF8.GetString(data).Split('|');

        int idModelo = int.Parse(partes[0], CultureInfo.InvariantCulture);
        string descripcion = partes[1];
        decimal precio = decimal.Parse(partes[2], CultureInfo.InvariantCulture);
        DateTime fechaEntrega = DateTime.Parse(partes[3], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        int nuevoStock = int.Parse(partes[4], CultureInfo.InvariantCulture);
        string nombreImagenNueva = partes[5];
        string usuarioSolicitante = partes[6];

        bool exito = DbContext.Instance.ModificarModeloVehiculo(
            idModelo, descripcion, precio, fechaEntrega, nuevoStock, nombreImagenNueva, usuarioSolicitante,
            out string mensajeError);

        if (exito)
        {
            EnviarOk(clientSocket, cmd, Array.Empty<byte>());
        }
        else
        {
            EnviarError(clientSocket, cmd, mensajeError);
        }
    }

    // Payload: IdModelo|UsuarioSolicitante
    private static void ManejarEliminarVehiculo(Socket clientSocket, short cmd, byte[] data)
    {
        string[] partes = Encoding.UTF8.GetString(data).Split('|');
        int idModelo = int.Parse(partes[0], CultureInfo.InvariantCulture);
        string usuarioSolicitante = partes[1];

        bool exito = DbContext.Instance.EliminarModeloVehiculo(
            idModelo, usuarioSolicitante, out string mensajeError, out string? nombreImagenBorrar);

        if (!exito)
        {
            EnviarError(clientSocket, cmd, mensajeError);
            return;
        }

        // Borrado físico de la imagen del disco (SR3): un fallo acá no debe tumbar el hilo del cliente
        if (!string.IsNullOrWhiteSpace(nombreImagenBorrar))
        {
            string carpetaImagenes = Path.Combine(AppContext.BaseDirectory, "Imagenes");
            string rutaImagen = Path.Combine(carpetaImagenes, Path.GetFileName(nombreImagenBorrar));

            try
            {
                File.Delete(rutaImagen);
            }
            catch (IOException ex)
            {
                Console.WriteLine($"No se pudo borrar la imagen '{nombreImagenBorrar}': {ex.Message}");
            }
        }

        EnviarOk(clientSocket, cmd, Array.Empty<byte>());
    }

    // DATOS de la respuesta: "OK" si no hay payload, o "OK|<payload>" si lo hay
    private static void EnviarOk(Socket clientSocket, short cmd, byte[] datos)
    {
        byte[] prefijo = Encoding.UTF8.GetBytes(
            datos.Length == 0
                ? ProtocolConstants.STATUS_OK
                : ProtocolConstants.STATUS_OK + ProtocolConstants.SEPARATOR);

        byte[] cuerpo = new byte[prefijo.Length + datos.Length];
        prefijo.CopyTo(cuerpo, 0);
        datos.CopyTo(cuerpo, prefijo.Length);

        new Frame(ProtocolConstants.RES, cmd, cuerpo).Send(clientSocket);
    }

    // DATOS de la respuesta: "ER|<mensaje>"
    private static void EnviarError(Socket clientSocket, short cmd, string mensaje)
    {
        byte[] cuerpo = Encoding.UTF8.GetBytes(
            ProtocolConstants.STATUS_ERROR + ProtocolConstants.SEPARATOR + mensaje);

        new Frame(ProtocolConstants.RES, cmd, cuerpo).Send(clientSocket);
    }
}
