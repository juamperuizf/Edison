using System;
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
    private const int TIEMPO_TIMER_MS_POR_DEFECTO = 10000;

    // Banderas de control de los bucles del servidor (SR4): permiten un cierre controlado
    // en vez de bucles while (true) que solo terminan matando el proceso.
    private static bool _servidorActivo = true;
    private static bool _ejecutandoTimer = true;

    static void Main(string[] args)
    {
        string ip = ConfigurationManager.AppSettings["IP"] ?? IP_POR_DEFECTO;

        int puerto = int.TryParse(ConfigurationManager.AppSettings["Puerto"], out int puertoConfig)
            ? puertoConfig
            : PUERTO_POR_DEFECTO;

        int tiempoTimerMs = int.TryParse(ConfigurationManager.AppSettings["TiempoTimerMs"], out int tiempoConfig)
            ? tiempoConfig
            : TIEMPO_TIMER_MS_POR_DEFECTO;

        IPEndPoint localEndPoint = new IPEndPoint(IPAddress.Parse(ip), puerto);
        Socket serverSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

        serverSocket.Bind(localEndPoint);
        Console.WriteLine($"Servidor asociado a: {localEndPoint.Address}:{localEndPoint.Port}");

        serverSocket.Listen(10);
        Console.WriteLine($"Escuchando en puerto: {localEndPoint.Port}");

        // Hilo de fondo que procesa reservas pendientes cada 'tiempoTimerMs'
        Thread timerThread = new Thread(() =>
        {
            while (_ejecutandoTimer)
            {
                try
                {
                    DbContext.Instance.ProcesarReservasPendientes();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error procesando reservas pendientes: {ex.Message}");
                }

                Thread.Sleep(tiempoTimerMs);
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
                new Thread(() => HandleClient(clientSocket)).Start();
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
    // corta las banderas de los bucles y cierra el socket de escucha para desbloquear el Accept().
    private static void EscucharApagado(Socket serverSocket)
    {
        Console.WriteLine("Escriba 'q' y presione Enter para apagar el servidor.");
        bool escuchandoConsola = true;

        while (escuchandoConsola)
        {
            string? comando = Console.ReadLine();

            if (comando != null && comando.Trim().Equals("q", StringComparison.OrdinalIgnoreCase))
            {
                escuchandoConsola = false;
                _servidorActivo = false;
                _ejecutandoTimer = false;
                serverSocket.Close();
            }
        }
    }

    public static void HandleClient(Socket clientSocket)
    {
        Console.WriteLine($"Cliente conectado desde: {clientSocket.RemoteEndPoint}");
        bool conectado = true;

        while (conectado)
        {
            try
            {
                Frame requestFrame = Frame.Receive(clientSocket);
                ProcesarComando(clientSocket, requestFrame);
            }
            catch (SocketException ex)
            {
                Console.WriteLine($"Cliente desconectado: {ex.Message}");
                conectado = false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Frame inválido o error inesperado atendiendo al cliente: {ex.Message}");
                conectado = false;
            }
        }

        NetworkHelper.CerrarSocket(clientSocket);
    }

    private static void ProcesarComando(Socket clientSocket, Frame requestFrame)
    {
        switch (requestFrame.Cmd)
        {
            case ProtocolConstants.CMD_LOGIN:
                ManejarLogin(clientSocket, requestFrame.Data);
                break;

            case ProtocolConstants.CMD_REGISTRO_USUARIO:
                ManejarRegistro(clientSocket, requestFrame.Data);
                break;

            case ProtocolConstants.CMD_ALTA_VEHICULO:
                ManejarAltaVehiculo(clientSocket, requestFrame.Data);
                break;

            case ProtocolConstants.CMD_LISTAR_VEHICULOS:
                ManejarListarVehiculos(clientSocket);
                break;

            case ProtocolConstants.CMD_RESERVAR:
                ManejarReservar(clientSocket, requestFrame.Data);
                break;

            case ProtocolConstants.CMD_MODIFICAR_VEHICULO:
                ManejarModificarVehiculo(clientSocket, requestFrame.Data);
                break;

            case ProtocolConstants.CMD_ELIMINAR_VEHICULO:
                ManejarEliminarVehiculo(clientSocket, requestFrame.Data);
                break;

            default:
                EnviarError(clientSocket, "Comando no soportado.");
                break;
        }
    }

    // Payload: NombreUsuario|Contrasena
    private static void ManejarLogin(Socket clientSocket, byte[] data)
    {
        string[] partes = Encoding.UTF8.GetString(data).Split('|');
        string nombreUsuario = partes[0];
        string contrasena = partes.Length > 1 ? partes[1] : string.Empty;

        Usuario? usuario = DbContext.Instance.ValidarLogin(nombreUsuario, contrasena);

        if (usuario != null)
        {
            EnviarOk(clientSocket, Encoding.UTF8.GetBytes(usuario.Serialize()));
        }
        else
        {
            EnviarError(clientSocket, "Usuario o contraseña incorrectos.");
        }
    }

    // Payload: NombreUsuario|Contrasena|EsAdministrador (formato de Usuario.Serialize())
    private static void ManejarRegistro(Socket clientSocket, byte[] data)
    {
        Usuario nuevoUsuario = Usuario.Deserialize(Encoding.UTF8.GetString(data));
        bool registrado = DbContext.Instance.RegistrarUsuario(nuevoUsuario);

        if (registrado)
        {
            EnviarOk(clientSocket, Array.Empty<byte>());
        }
        else
        {
            EnviarError(clientSocket, "El nombre de usuario ya existe.");
        }
    }

    // Payload: [4 bytes largo de metadata][metadata = ModeloVehiculo.Serialize(), con Id=0 y
    // UnidadesDisponibles=UnidadesReservadas=0 como placeholders][bytes de la imagen]
    private static void ManejarAltaVehiculo(Socket clientSocket, byte[] data)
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

        EnviarOk(clientSocket, Encoding.UTF8.GetBytes(modelo.Serialize()));
    }

    // Sin payload. Respuesta: modelos serializados, uno por línea
    private static void ManejarListarVehiculos(Socket clientSocket)
    {
        string listado = string.Join("\n", DbContext.Instance.ObtenerModelosVehiculo().Select(m => m.Serialize()));
        EnviarOk(clientSocket, Encoding.UTF8.GetBytes(listado));
    }

    // Payload: NombreUsuario|IdModeloVehiculo
    private static void ManejarReservar(Socket clientSocket, byte[] data)
    {
        string[] partes = Encoding.UTF8.GetString(data).Split('|');
        string nombreUsuario = partes[0];
        int idModelo = int.Parse(partes[1]);

        Reserva? reserva = DbContext.Instance.Reservar(nombreUsuario, idModelo);

        if (reserva != null)
        {
            EnviarOk(clientSocket, Encoding.UTF8.GetBytes(reserva.Serialize()));
        }
        else
        {
            EnviarError(clientSocket, "No hay unidades disponibles para reservar.");
        }
    }

    // Payload: IdModelo|Descripcion|Precio|FechaEntregaPrometida|NuevoStock|NombreImagenNueva|UsuarioSolicitante
    private static void ManejarModificarVehiculo(Socket clientSocket, byte[] data)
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
            EnviarOk(clientSocket, Array.Empty<byte>());
        }
        else
        {
            EnviarError(clientSocket, mensajeError);
        }
    }

    // Payload: IdModelo|UsuarioSolicitante
    private static void ManejarEliminarVehiculo(Socket clientSocket, byte[] data)
    {
        string[] partes = Encoding.UTF8.GetString(data).Split('|');
        int idModelo = int.Parse(partes[0], CultureInfo.InvariantCulture);
        string usuarioSolicitante = partes[1];

        bool exito = DbContext.Instance.EliminarModeloVehiculo(
            idModelo, usuarioSolicitante, out string mensajeError, out string? nombreImagenBorrar);

        if (!exito)
        {
            EnviarError(clientSocket, mensajeError);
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

        EnviarOk(clientSocket, Array.Empty<byte>());
    }

    private static void EnviarOk(Socket clientSocket, byte[] data)
    {
        new Frame(ProtocolConstants.RES, ProtocolConstants.RES_OK, data).Send(clientSocket);
    }

    private static void EnviarError(Socket clientSocket, string mensaje)
    {
        new Frame(ProtocolConstants.RES, ProtocolConstants.RES_ERROR, Encoding.UTF8.GetBytes(mensaje)).Send(clientSocket);
    }
}
