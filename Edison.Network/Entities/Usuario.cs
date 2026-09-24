using System;

namespace Edison.Network.Entities
{
    // Usuario del sistema. No hay roles: todos los usuarios tienen los mismos permisos y solo el
    // creador de un modelo puede modificarlo o darlo de baja.
    public class Usuario
    {
        public string NombreUsuario { get; set; } // clave única
        public string Contrasena { get; set; }

        public Usuario()
        {
            NombreUsuario = string.Empty;
            Contrasena = string.Empty;
        }

        public Usuario(string nombreUsuario, string contrasena)
        {
            NombreUsuario = nombreUsuario;
            Contrasena = contrasena;
        }

        public override string ToString()
        {
            return $"Usuario: {NombreUsuario}";
        }

        // Formato: NombreUsuario|Contrasena
        public string Serialize()
        {
            return string.Join("|", NombreUsuario, Contrasena);
        }

        public static Usuario Deserialize(string data)
        {
            if (string.IsNullOrEmpty(data))
                throw new ArgumentException("La cadena no puede ser nula o vacía.", nameof(data));

            string[] partes = data.Split('|');
            if (partes.Length != 2)
                throw new FormatException("El formato de la cadena no corresponde a un Usuario.");

            return new Usuario(
                partes[0],
                partes[1]);
        }
    }
}
