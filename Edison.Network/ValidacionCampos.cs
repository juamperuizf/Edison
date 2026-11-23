namespace Edison.Network
{
    // Reglas para los campos de texto que viajan en DATOS. La serialización es manual con
    // separadores, así que un campo que contenga uno de ellos correría el resto de los campos
    // (o partiría un registro en dos) al deserializar del otro lado.
    public static class ValidacionCampos
    {
        // Largo de las columnas de nombres (usuario y modelo) en la base de datos
        public const int LARGO_MAXIMO_NOMBRE = 255;

        // Válido: no nulo, no vacío ni solo espacios, y sin los caracteres reservados del protocolo
        public static bool EsCampoValido(string? valor)
        {
            return !string.IsNullOrWhiteSpace(valor)
                   && !valor.Contains(ProtocolConstants.SEPARATOR)
                   && !valor.Contains(ProtocolConstants.LINE_SEPARATOR)
                   && !valor.Contains('\r');
        }

        // Un campo válido que además entra en la columna de nombres
        public static bool EsNombreValido(string? valor)
        {
            return EsCampoValido(valor) && valor!.Length <= LARGO_MAXIMO_NOMBRE;
        }
    }
}
