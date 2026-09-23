using System;

namespace Edison.Network
{
    // Se lanza cuando una trama recibida no respeta el formato del protocolo
    // (header inválido, CMD o LARGO con caracteres no numéricos, o LARGO por encima del tope).
    public class ProtocolException : Exception
    {
        public ProtocolException()
        {
        }

        public ProtocolException(string message) : base(message)
        {
        }

        public ProtocolException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }
}
