using System;
using System.Net.Sockets;
using System.Text;

namespace Edison.Network
{
    public class Frame
    {
        public string Header { get; set; } // "REQ" o "RES"
        public short Cmd { get; set; }     // Código de comando
        public byte[] Data { get; set; }   // Cuerpo de datos en bytes

        public Frame(string header, short cmd, byte[] data)
        {
            Header = header;
            Cmd = cmd;
            Data = data ?? new byte[0];
        }

        // Empaqueta y envía la trama completa por la red
        public void Send(Socket socket)
        {
            var dataHelper = new NetworkDataHelper(socket);

            byte[] headerBytes = Encoding.UTF8.GetBytes(Header);      // 3 bytes
            byte[] cmdBytes = BitConverter.GetBytes(Cmd);             // 2 bytes
            byte[] lengthBytes = BitConverter.GetBytes(Data.Length);  // 4 bytes

            // 1. Enviar los 9 bytes fijos de la cabecera
            dataHelper.Send(headerBytes);
            dataHelper.Send(cmdBytes);
            dataHelper.Send(lengthBytes);

            // 2. Enviar el cuerpo variable si contiene datos
            if (Data.Length > 0)
            {
                dataHelper.Send(Data);
            }
        }

        // Recibe y reconstruye la trama desde la red
        public static Frame Receive(Socket socket)
        {
            var dataHelper = new NetworkDataHelper(socket);

            // 1. Leer los 9 bytes fijos de la cabecera
            byte[] headerBytes = dataHelper.Receive(ProtocolConstants.HEADER_SIZE);
            byte[] cmdBytes = dataHelper.Receive(ProtocolConstants.CMD_SIZE);
            byte[] lengthBytes = dataHelper.Receive(ProtocolConstants.LENGTH_SIZE);

            string header = Encoding.UTF8.GetString(headerBytes);
            short cmd = BitConverter.ToInt16(cmdBytes, 0);
            int dataLength = BitConverter.ToInt32(lengthBytes, 0);

            // 2. Leer el cuerpo de datos de 'dataLength' bytes
            byte[] dataBytes = new byte[0];
            if (dataLength > 0)
            {
                dataBytes = dataHelper.Receive(dataLength);
            }

            return new Frame(header, cmd, dataBytes);
        }
    }
}
