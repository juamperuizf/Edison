using System;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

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

        // Empaqueta y envía la trama completa por la red en un solo envío
        public async Task SendAsync(NetworkStream stream, CancellationToken cancellationToken = default)
        {
            if (Header != ProtocolConstants.REQ && Header != ProtocolConstants.RES)
            {
                throw new ProtocolException($"Header de trama inválido: '{Header}'.");
            }

            if (Cmd < 0 || Cmd > ProtocolConstants.MAX_CMD)
            {
                throw new ProtocolException($"CMD de trama fuera de rango: {Cmd}.");
            }

            if (Data.Length > ProtocolConstants.MAX_DATA_LENGTH)
            {
                throw new ProtocolException(
                    $"DATOS supera el tope de {ProtocolConstants.MAX_DATA_LENGTH} bytes.");
            }

            byte[] headerBytes = Encoding.UTF8.GetBytes(Header);
            byte[] cmdBytes = Encoding.UTF8.GetBytes(Cmd.ToString("D" + ProtocolConstants.CMD_SIZE));
            byte[] lengthBytes = Encoding.UTF8.GetBytes(Data.Length.ToString("D" + ProtocolConstants.LENGTH_SIZE));

            byte[] trama = new byte[headerBytes.Length + cmdBytes.Length + lengthBytes.Length + Data.Length];

            int offset = 0;

            headerBytes.CopyTo(trama, offset);
            offset += headerBytes.Length;

            cmdBytes.CopyTo(trama, offset);
            offset += cmdBytes.Length;

            lengthBytes.CopyTo(trama, offset);
            offset += lengthBytes.Length;

            Data.CopyTo(trama, offset);

            var dataHelper = new NetworkDataHelper(stream);
            await dataHelper.SendAsync(trama, cancellationToken);
        }

        // Recibe y reconstruye la trama desde la red, validando el formato de caracteres
        public static async Task<Frame> ReceiveAsync(NetworkStream stream, CancellationToken cancellationToken = default)
        {
            var dataHelper = new NetworkDataHelper(stream);

            // Cada campo se valida apenas se lee: si el header ya es inválido, no tiene sentido
            // (ni es seguro) quedar esperando bytes de CMD/LARGO que quizás nunca lleguen.
            byte[] headerBytes = await dataHelper.ReceiveAsync(ProtocolConstants.HEADER_SIZE, cancellationToken);
            string header = Encoding.UTF8.GetString(headerBytes);

            if (header != ProtocolConstants.REQ && header != ProtocolConstants.RES)
            {
                throw new ProtocolException($"Header de trama inválido: '{header}'.");
            }

            byte[] cmdBytes = await dataHelper.ReceiveAsync(ProtocolConstants.CMD_SIZE, cancellationToken);
            string cmdTexto = Encoding.UTF8.GetString(cmdBytes);

            if (!EsSoloDigitos(cmdTexto, ProtocolConstants.CMD_SIZE))
            {
                throw new ProtocolException($"CMD de trama inválido: '{cmdTexto}'.");
            }

            byte[] lengthBytes = await dataHelper.ReceiveAsync(ProtocolConstants.LENGTH_SIZE, cancellationToken);
            string largoTexto = Encoding.UTF8.GetString(lengthBytes);

            if (!EsSoloDigitos(largoTexto, ProtocolConstants.LENGTH_SIZE))
            {
                throw new ProtocolException($"LARGO de trama inválido: '{largoTexto}'.");
            }

            short cmd = short.Parse(cmdTexto);
            int dataLength = int.Parse(largoTexto);

            if (dataLength > ProtocolConstants.MAX_DATA_LENGTH)
            {
                throw new ProtocolException($"LARGO de trama por encima del tope: {dataLength}.");
            }

            byte[] dataBytes = new byte[0];
            if (dataLength > 0)
            {
                dataBytes = await dataHelper.ReceiveAsync(dataLength, cancellationToken);
            }

            return new Frame(header, cmd, dataBytes);
        }

        // Compara contra el rango ASCII '0'-'9' en vez de char.IsDigit: char.IsDigit acepta
        // dígitos Unicode (por ejemplo, dígitos arábigo-índicos) que short.Parse/int.Parse
        // no reconocen, y exige además que el texto tenga exactamente la longitud esperada,
        // porque un carácter multibyte mal formado puede decodificar a menos caracteres de los
        // bytes leídos.
        private static bool EsSoloDigitos(string valor, int longitudEsperada)
        {
            return valor.Length == longitudEsperada && valor.All(c => c >= '0' && c <= '9');
        }
    }
}
