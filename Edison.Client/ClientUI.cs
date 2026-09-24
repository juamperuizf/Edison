using System.Globalization;
using System.IO;
using Edison.Network.Entities;

namespace Edison.Client;

public class ClientUI
{
    private readonly ClientService _servicio;
    // Nombre del usuario con sesión abierta en el servidor; null si no hay sesión
    private string? _usuarioActual;
    private bool _salir;

    public ClientUI(ClientService servicio)
    {
        _servicio = servicio;
    }

    public void Ejecutar()
    {
        while (!_salir)
        {
            try
            {
                if (_usuarioActual == null)
                {
                    MostrarMenuPublico();
                }
                else
                {
                    MostrarMenuAutenticado(_usuarioActual);
                }
            }
            catch (InvalidOperationException ex)
            {
                Console.WriteLine($"No se pudo completar: {ex.Message}");
            }
        }
    }

    private void MostrarMenuPublico()
    {
        Console.WriteLine();
        Console.WriteLine("--- EDISON ---");
        Console.WriteLine("1 - Registrarse");
        Console.WriteLine("2 - Iniciar sesión");
        Console.WriteLine("0 - Salir");
        Console.Write("Opción: ");

        string? opcion = Console.ReadLine();

        switch (opcion)
        {
            case "1":
                Registrar();
                break;

            case "2":
                IniciarSesion();
                break;

            case "0":
            case null:
                _salir = true;
                break;

            default:
                Console.WriteLine("Opción inválida.");
                break;
        }
    }

    private void MostrarMenuAutenticado(string usuario)
    {
        Console.WriteLine();
        Console.WriteLine($"--- Sesión de {usuario} ---");
        Console.WriteLine("1 - Listar vehículos");
        Console.WriteLine("2 - Dar de alta un vehículo");
        Console.WriteLine("3 - Cerrar sesión");
        Console.WriteLine("0 - Salir");
        Console.Write("Opción: ");

        string? opcion = Console.ReadLine();

        switch (opcion)
        {
            case "1":
                ListarVehiculos();
                break;

            case "2":
                AltaVehiculo(usuario);
                break;

            case "3":
                CerrarSesion();
                break;

            case "0":
            case null:
                _salir = true;
                break;

            default:
                Console.WriteLine("Opción inválida.");
                break;
        }
    }

    private void Registrar()
    {
        Console.WriteLine();
        Console.WriteLine("--- Registro ---");

        string nombreUsuario = LeerCampo("Nombre de usuario: ");
        string contrasena = LeerCampo("Contraseña: ");

        _servicio.Registrar(nombreUsuario, contrasena);

        Console.WriteLine(
            "Usuario registrado correctamente. Ya podés iniciar sesión.");
    }

    private void IniciarSesion()
    {
        Console.WriteLine();
        Console.WriteLine("--- Login ---");

        string nombreUsuario = LeerCampo("Nombre de usuario: ");
        string contrasena = LeerCampo("Contraseña: ");

        _usuarioActual = _servicio.Login(nombreUsuario, contrasena);

        Console.WriteLine($"Bienvenido, {_usuarioActual}.");
    }

    private void CerrarSesion()
    {
        // Si el servidor responde ER se muestra el motivo, pero la sesión local se
        // limpia igual: quedarse "logueado" en el cliente sin poder cerrar sería peor.
        // SocketException no se atrapa: si se cayó la conexión tiene que seguir subiendo.
        try
        {
            _servicio.Logout();
        }
        catch (InvalidOperationException ex)
        {
            Console.WriteLine($"El servidor no pudo cerrar la sesión: {ex.Message}");
        }
        finally
        {
            _usuarioActual = null;

            Console.WriteLine("Sesión cerrada.");
        }
    }

    private void ListarVehiculos()
    {
        List<ModeloVehiculo> vehiculos = _servicio.ListarVehiculos();

        Console.WriteLine();
        Console.WriteLine("--- Vehículos ---");

        if (vehiculos.Count == 0)
        {
            Console.WriteLine("No hay vehículos registrados.");
            return;
        }

        foreach (ModeloVehiculo vehiculo in vehiculos)
        {
            Console.WriteLine(vehiculo);
        }
    }

    private void AltaVehiculo(string usuario)
    {
        Console.WriteLine();
        Console.WriteLine("--- Alta de vehículo ---");

        string nombre = LeerCampo("Nombre del modelo: ");
        string descripcion = LeerCampo("Descripción: ");
        decimal precio = LeerPrecio();
        DateTime fechaEntrega = LeerFechaEntrega();
        int stock = LeerStock();

        string nombreImagen = string.Empty;
        byte[] imagen = Array.Empty<byte>();

        Console.Write(
            "Ruta de imagen JPG o PNG (Enter para continuar sin imagen): ");

        string? entrada = Console.ReadLine();

        if (entrada == null)
        {
            throw new OperationCanceledException(
                "Se terminó la entrada de consola.");
        }

        // Si no se ingresa una ruta manda el vehículo sin imagen
        if (!string.IsNullOrWhiteSpace(entrada))
        {
            string ruta = entrada.Trim();
            ruta = ruta.Trim('"');

            // Este try-catch cubre la lectura del archivo nada mas
            try
            {
                if (!File.Exists(ruta))
                {
                    Console.WriteLine(
                        "No existe ese archivo. El alta no fue enviada.");
                    return;
                }

                string extension = Path.GetExtension(ruta);
                extension = extension.ToLowerInvariant();

                if (extension != ".jpg" &&
                    extension != ".jpeg" &&
                    extension != ".png")
                {
                    Console.WriteLine(
                        "Seleccioná un archivo JPG o PNG. El alta no fue enviada.");
                    return;
                }

                imagen = File.ReadAllBytes(ruta);

                if (imagen.Length == 0)
                {
                    Console.WriteLine(
                        "El archivo está vacío. El alta no fue enviada.");
                    return;
                }

                string identificador = Guid.NewGuid().ToString("N");
                nombreImagen = identificador + extension;
            }
            catch (UnauthorizedAccessException)
            {
                Console.WriteLine(
                    "No tenés permiso para leer la imagen. El alta no fue enviada.");
                return;
            }
            catch (IOException ex)
            {
                Console.WriteLine(
                    $"No se pudo leer la imagen: {ex.Message}. El alta no fue enviada.");
                return;
            }
            catch (ArgumentException ex)
            {
                Console.WriteLine(
                    $"La ruta no es válida: {ex.Message}. El alta no fue enviada.");
                return;
            }
            catch (NotSupportedException ex)
            {
                Console.WriteLine(
                    $"La ruta no es compatible: {ex.Message}. El alta no fue enviada.");
                return;
            }
        }

        ModeloVehiculo modelo = new ModeloVehiculo
        {
            NombreModelo = nombre,
            Descripcion = descripcion,
            Precio = precio,
            FechaEntregaPrometida = fechaEntrega,
            StockInicial = stock,
            NombreImagen = nombreImagen,
            // El servidor lo pisa con el usuario de la sesión; se completa
            // igual para que el modelo viaje con todos sus campos.
            CreadoPorUsuario = usuario
        };

        // Aca se envia 
        ModeloVehiculo creado = _servicio.AltaVehiculo(modelo, imagen);

        Console.WriteLine(
            $"Vehículo registrado correctamente. ID asignado: {creado.Id}");

        Console.WriteLine(creado);
    }

    private static decimal LeerPrecio()
    {
        while (true)
        {
            string texto = LeerCampo(
                "Precio, usando punto para decimales (ejemplo: 25000.50): ");

            try
            {
                decimal precio = decimal.Parse(
                    texto,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture);

                if (precio > 0)
                {
                    return precio;
                }

                Console.WriteLine("El precio debe ser mayor que cero.");
            }
            catch (FormatException)
            {
                Console.WriteLine(
                    "Ingresá un precio válido, con punto decimal y sin separadores de miles.");
            }
            catch (OverflowException)
            {
                Console.WriteLine("El precio ingresado es demasiado grande.");
            }
        }
    }

    private static DateTime LeerFechaEntrega()
    {
        while (true)
        {
            string texto = LeerCampo(
                "Fecha de entrega prometida (dd/MM/yyyy): ");

            try
            {
                DateTime fecha = DateTime.ParseExact(
                    texto,
                    "dd/MM/yyyy",
                    CultureInfo.InvariantCulture);

                return fecha;
            }
            catch (FormatException)
            {
                Console.WriteLine(
                    "Ingresá una fecha válida, por ejemplo: 25/12/2026.");
            }
        }
    }

    private static int LeerStock()
    {
        while (true)
        {
            string texto = LeerCampo("Stock inicial: ");

            try
            {
                int stock = int.Parse(texto);

                if (stock >= 0)
                {
                    return stock;
                }

                Console.WriteLine("El stock no puede ser negativo.");
            }
            catch (FormatException)
            {
                Console.WriteLine("Ingresá un número entero.");
            }
            catch (OverflowException)
            {
                Console.WriteLine("El stock ingresado es demasiado grande.");
            }
        }
    }

    private static string LeerCampo(string mensaje)
    {
        while (true)
        {
            Console.Write(mensaje);
            string? valor = Console.ReadLine();

            if (valor == null)
            {
                throw new OperationCanceledException(
                    "Se terminó la entrada de consola.");
            }

            if (string.IsNullOrWhiteSpace(valor))
            {
                Console.WriteLine("El campo no puede estar vacío.");
                continue;
            }

            if (valor.Contains('|'))
            {
                Console.WriteLine("El campo no puede contener '|'.");
                continue;
            }

            return valor;
        }
    }
}