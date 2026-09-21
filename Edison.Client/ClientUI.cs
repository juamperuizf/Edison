using Edison.Network.Entities;

namespace Edison.Client;

public class ClientUI
{
    private readonly ClientService _servicio;
    private Usuario? _usuarioActual;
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

    private void MostrarMenuAutenticado(Usuario usuario)
    {
        Console.WriteLine();
        Console.WriteLine($"--- Sesión de {usuario.NombreUsuario} ---");
        Console.WriteLine("1 - Cerrar sesión");
        Console.WriteLine("0 - Salir");
        Console.Write("Opción: ");

        string? opcion = Console.ReadLine();

        switch (opcion)
        {
            case "1":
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

        Console.WriteLine($"Bienvenido, {_usuarioActual.NombreUsuario}.");
    }

    private void CerrarSesion()
    {
        _usuarioActual = null;

        Console.WriteLine("Sesión cerrada en el cliente.");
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