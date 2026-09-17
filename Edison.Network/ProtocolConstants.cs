namespace Edison.Network
{
    public static class ProtocolConstants
    {
        // Identificadores de flujo
        public const string REQ = "REQ"; // Petición (Cliente -&gt; Servidor)
        public const string RES = "RES"; // Respuesta (Servidor -&gt; Cliente)

        // Tamaños fijos de la cabecera sugeridos en la letra (en bytes)
        public const int HEADER_SIZE = 3; // 3 bytes para "REQ" o "RES"
        public const int CMD_SIZE = 2;    // 2 bytes para el comando (short)
        public const int LENGTH_SIZE = 4; // 4 bytes para el largo (int)

        // Códigos de Comando (CMD)
        public const short CMD_LOGIN = 1;
        public const short CMD_REGISTRO_USUARIO = 2;
        public const short CMD_ALTA_VEHICULO = 3;
        public const short CMD_LISTAR_VEHICULOS = 4;
        public const short CMD_RESERVAR = 5;

        // Códigos de Estado de Respuesta (RES)
        public const short RES_OK = 200;
        public const short RES_ERROR = 500;
    }
}