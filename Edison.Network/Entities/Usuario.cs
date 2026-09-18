using System;

namespace Edison.Network.Entities
{
    // Usuario del sistema. El mismo tipo sirve para clientes y para administradores/vendedores,
    // el rol se distingue con EsAdministrador.
    public class Usuario
    {
        public string NombreUsuario { get; set; } // clave única
        public string Contrasena { get; set; }
        public bool EsAdministrador { get; set; }

        public Usuario()
        {
            NombreUsuario = string.Empty;
            Contrasena = string.Empty;
            EsAdministrador = false;
        }

        public Usuario(string nombreUsuario, string contrasena, bool esAdministrador)
        {
            NombreUsuario = nombreUsuario;
            Contrasena = contrasena;
            EsAdministrador = esAdministrador;
        }

        public override string ToString()
        {
            string rol = EsAdministrador ? "Administrador" : "Cliente";
            return $"Usuario: {NombreUsuario} ({rol})";
        }

        // Formato: NombreUsuario|Contrasena|EsAdministrador
        public string Serialize()
        {
            return string.Join("|", NombreUsuario, Contrasena, EsAdministrador);
        }

        public static Usuario Deserialize(string data)
        {
            if (string.IsNullOrEmpty(data))
                throw new ArgumentException("La cadena no puede ser nula o vacía.", nameof(data));

            string[] partes = data.Split('|');
            if (partes.Length != 3)
                throw new FormatException("El formato de la cadena no corresponde a un Usuario.");

            return new Usuario(
                partes[0],
                partes[1],
                bool.Parse(partes[2]));
        }
    }
}
