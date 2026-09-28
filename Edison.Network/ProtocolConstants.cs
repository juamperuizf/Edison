using System;

namespace Edison.Network
{
    public static class ProtocolConstants
    {
        // Identificadores de flujo
        public const string REQ = "REQ"; // Petición (Cliente -> Servidor)
        public const string RES = "RES"; // Respuesta (Servidor -> Cliente)

        // Protocolo orientado a caracteres: cada campo del header se codifica como texto
        // (ASCII/UTF-8), alineado a la derecha y relleno con '0' donde corresponde.
        public const int HEADER_SIZE = 3; // 3 caracteres para "REQ" o "RES"
        public const int CMD_SIZE = 2;    // 2 dígitos para el comando ("00" a "99")
        public const int LENGTH_SIZE = 8; // 8 dígitos para el largo de DATOS en bytes UTF-8

        // Tope de DATOS derivado del ancho de LARGO: con LENGTH_SIZE dígitos el máximo
        // representable es 10^LENGTH_SIZE - 1 (99.999.999 para LENGTH_SIZE = 8).
        public static readonly int MAX_DATA_LENGTH = (int)Math.Pow(10, LENGTH_SIZE) - 1;

        // Tope de CMD derivado del ancho de CMD_SIZE: con CMD_SIZE dígitos el máximo
        // representable es 10^CMD_SIZE - 1 (99 para CMD_SIZE = 2).
        public static readonly short MAX_CMD = (short)(Math.Pow(10, CMD_SIZE) - 1);

        // Estado de la respuesta, primer campo de DATOS en toda trama RES
        public const string STATUS_OK = "OK";
        public const string STATUS_ERROR = "ER";
        public const char SEPARATOR = '|';

        // Separa registros dentro de un mismo DATOS (por ejemplo, un modelo por línea en el listado),
        // así que tampoco puede aparecer adentro de un campo.
        public const char LINE_SEPARATOR = '\n';

        // Códigos de Comando (CMD)
        public const short CMD_LOGIN = 1;
        public const short CMD_REGISTRO_USUARIO = 2;
        public const short CMD_ALTA_VEHICULO = 3;
        public const short CMD_LISTAR_VEHICULOS = 4;
        public const short CMD_RESERVAR = 5;
        public const short CMD_MODIFICAR_VEHICULO = 6;
        public const short CMD_ELIMINAR_VEHICULO = 7;
        public const short CMD_CONFIRMAR_RESERVA = 8;
        public const short CMD_RECHAZAR_RESERVA = 9;
        public const short CMD_COMPRAR_VEHICULO = 10;
        public const short CMD_HISTORIAL = 11;
        public const short CMD_LOGOUT = 12;
        public const short CMD_CANCELAR_RESERVA = 16;
        public const short CMD_MIS_RESERVAS = 17;
        public const short CMD_DESCARGAR_IMAGEN = 18;
    }
}
