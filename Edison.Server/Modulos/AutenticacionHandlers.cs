using System.Net.Sockets;
using System.Text;
using Edison.Network;

namespace Edison.Server.Modulos;

// Módulo de autenticación (CR1): login, registro y logout. Reciben la sesión de la conexión porque
// login y logout son los únicos comandos que la modifican; el resto solo la lee en Program.cs.
internal static class AutenticacionHandlers
{
    // Login y registro usan el mismo payload: NombreUsuario|Contrasena
    private const int CANTIDAD_CAMPOS_CREDENCIALES = 2;

    // Payload: NombreUsuario|Contrasena. Respuesta: OK|NombreUsuario (nunca se devuelve la contraseña)
    public static void ManejarLogin(Socket clientSocket, short cmd, byte[] data, SesionCliente sesion)
    {
        string[] partes = Encoding.UTF8.GetString(data).Split(ProtocolConstants.SEPARATOR);

        if (partes.Length != CANTIDAD_CAMPOS_CREDENCIALES)
        {
            Respuestas.EnviarError(clientSocket, cmd,
                "Formato de login inválido: se espera usuario y contraseña.");
            return;
        }

        string nombreUsuario = partes[0];
        string contrasena = partes[1];

        if (!DbContext.Instance.ValidarLoginAsync(nombreUsuario, contrasena)
                .GetAwaiter().GetResult())
        {
            // Un login fallido no toca la sesión que la conexión pudiera tener abierta
            Respuestas.EnviarError(clientSocket, cmd, "Usuario o contraseña incorrectos.");
            return;
        }

        // Si la conexión ya tenía sesión, un login correcto la reemplaza
        sesion.Iniciar(nombreUsuario);
        Respuestas.EnviarOk(clientSocket, cmd, Encoding.UTF8.GetBytes(nombreUsuario));
    }

    // Payload: NombreUsuario|Contrasena. Respuesta: OK
    public static void ManejarRegistro(Socket clientSocket, short cmd, byte[] data, SesionCliente sesion)
    {
        string[] partes = Encoding.UTF8.GetString(data).Split(ProtocolConstants.SEPARATOR);

        if (partes.Length != CANTIDAD_CAMPOS_CREDENCIALES)
        {
            Respuestas.EnviarError(clientSocket, cmd,
                $"Formato de registro inválido: se espera usuario y contraseña, sin '{ProtocolConstants.SEPARATOR}'.");
            return;
        }

        string nombreUsuario = partes[0];
        string contrasena = partes[1];

        // El cliente ya valida, pero el servidor no puede confiar en eso: un campo con un separador
        // rompería el formato de todo lo que después se serialice con ese nombre (historial, reservas...)
        if (!ValidacionCampos.EsCampoValido(nombreUsuario))
        {
            Respuestas.EnviarError(clientSocket, cmd,
                $"Nombre de usuario inválido: no puede estar vacío ni contener '{ProtocolConstants.SEPARATOR}' ni saltos de línea.");
            return;
        }

        if (!ValidacionCampos.EsCampoValido(contrasena))
        {
            Respuestas.EnviarError(clientSocket, cmd,
                $"Contraseña inválida: no puede estar vacía ni contener '{ProtocolConstants.SEPARATOR}' ni saltos de línea.");
            return;
        }

        if (DbContext.Instance.RegistrarUsuarioAsync(nombreUsuario, contrasena)
                .GetAwaiter().GetResult())
        {
            Respuestas.EnviarOk(clientSocket, cmd, Array.Empty<byte>());
        }
        else
        {
            Respuestas.EnviarError(clientSocket, cmd, "El nombre de usuario ya existe.");
        }
    }

    // Sin payload. Respuesta: OK. Program.cs ya exige sesión para llegar acá.
    public static void ManejarLogout(Socket clientSocket, short cmd, byte[] data, SesionCliente sesion)
    {
        sesion.Cerrar();
        Respuestas.EnviarOk(clientSocket, cmd, Array.Empty<byte>());
    }
}
