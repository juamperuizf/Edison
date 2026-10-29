using System;
using System.Linq;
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

        // El encabezado y DATOS se escriben por separado; los bytes de la trama no cambian.
        public async Task SendAsync(NetworkStream stream, CancellationToken cancellationToken = default)
        {
            await SendHeaderAsync(stream, Header, Cmd, Data.Length, cancellationToken);
            var dataHelper = new NetworkDataHelper(stream);
            await dataHelper.SendAsync(Data, cancellationToken);
        }

        public static async Task SendHeaderAsync(NetworkStream stream, string header, short cmd,
            long dataLength, CancellationToken cancellationToken = default)
        {
            if (header != ProtocolConstants.REQ && header != ProtocolConstants.RES)
                throw new ProtocolException($"Header de trama inválido: '{header}'.");
            if (cmd < 0 || cmd > ProtocolConstants.MAX_CMD)
                throw new ProtocolException($"CMD de trama fuera de rango: {cmd}.");
            if (dataLength < 0 || dataLength > ProtocolConstants.MAX_DATA_LENGTH)
                throw new ProtocolException($"DATOS supera el tope de {ProtocolConstants.MAX_DATA_LENGTH} bytes.");

            string texto = header +
                           cmd.ToString("D" + ProtocolConstants.CMD_SIZE) +
                           dataLength.ToString("D" + ProtocolConstants.LENGTH_SIZE);
            await new NetworkDataHelper(stream).SendAsync(Encoding.UTF8.GetBytes(texto), cancellationToken);
        }

        // Lee solamente el encabezado para poder recibir DATOS de una imagen por bloques.
        public static async Task<FrameHeader> ReceiveHeaderAsync(NetworkStream stream,
            CancellationToken cancellationToken = default)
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

            return new FrameHeader(header, cmd, dataLength);
        }

        // Recibe y reconstruye la trama normal. Para imágenes se usa ReceiveHeaderAsync
        // y se consume DATOS con StreamTransfer, sin reservar un arreglo del tamaño de la foto.
        public static async Task<Frame> ReceiveAsync(NetworkStream stream,
            CancellationToken cancellationToken = default)
        {
            FrameHeader header = await ReceiveHeaderAsync(stream, cancellationToken);
            byte[] data = await new NetworkDataHelper(stream)
                .ReceiveAsync(header.DataLength, cancellationToken);
            return new Frame(header.Header, header.Cmd, data);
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
