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
    public static async Task ManejarLoginAsync(NetworkStream stream, short cmd, byte[] data, SesionCliente sesion)
    {
        string[] partes = Encoding.UTF8.GetString(data).Split(ProtocolConstants.SEPARATOR);

        if (partes.Length != CANTIDAD_CAMPOS_CREDENCIALES)
        {
            await Respuestas.EnviarErrorAsync(stream, cmd,
                "Formato de login inválido: se espera usuario y contraseña.");
            return;
        }

        string nombreUsuario = partes[0];
        string contrasena = partes[1];

        if (!await DbContext.Instance.ValidarLoginAsync(nombreUsuario, contrasena))
        {
            // Un login fallido no toca la sesión que la conexión pudiera tener abierta
            await Respuestas.EnviarErrorAsync(stream, cmd, "Usuario o contraseña incorrectos.");
            return;
        }

        // Si la conexión ya tenía sesión, un login correcto la reemplaza
        sesion.Iniciar(nombreUsuario);
        await Respuestas.EnviarOkAsync(stream, cmd, Encoding.UTF8.GetBytes(nombreUsuario));
    }

    // Payload: NombreUsuario|Contrasena. Respuesta: OK
    public static async Task ManejarRegistroAsync(NetworkStream stream, short cmd, byte[] data, SesionCliente sesion)
    {
        string[] partes = Encoding.UTF8.GetString(data).Split(ProtocolConstants.SEPARATOR);

        if (partes.Length != CANTIDAD_CAMPOS_CREDENCIALES)
        {
            await Respuestas.EnviarErrorAsync(stream, cmd,
                $"Formato de registro inválido: se espera usuario y contraseña, sin '{ProtocolConstants.SEPARATOR}'.");
            return;
        }

        string nombreUsuario = partes[0];
        string contrasena = partes[1];

        // El cliente ya valida, pero el servidor no puede confiar en eso: un campo con un separador
        // rompería el formato de todo lo que después se serialice con ese nombre (historial, reservas...)
        if (!ValidacionCampos.EsNombreValido(nombreUsuario))
        {
            await Respuestas.EnviarErrorAsync(stream, cmd,
                $"Nombre de usuario inválido: no puede estar vacío, superar los {ValidacionCampos.LARGO_MAXIMO_NOMBRE} caracteres " +
                $"ni contener '{ProtocolConstants.SEPARATOR}' ni saltos de línea.");
            return;
        }

        if (!ValidacionCampos.EsCampoValido(contrasena))
        {
            await Respuestas.EnviarErrorAsync(stream, cmd,
                $"Contraseña inválida: no puede estar vacía ni contener '{ProtocolConstants.SEPARATOR}' ni saltos de línea.");
            return;
        }

        if (await DbContext.Instance.RegistrarUsuarioAsync(nombreUsuario, contrasena))
        {
            await Respuestas.EnviarOkAsync(stream, cmd, Array.Empty<byte>());
        }
        else
        {
            await Respuestas.EnviarErrorAsync(stream, cmd, "El nombre de usuario ya existe.");
        }
    }

    // Sin payload. Respuesta: OK. Program.cs ya exige sesión para llegar acá.
    public static async Task ManejarLogoutAsync(NetworkStream stream, short cmd, byte[] data, SesionCliente sesion)
    {
        sesion.Cerrar();
        await Respuestas.EnviarOkAsync(stream, cmd, Array.Empty<byte>());
    }
}
