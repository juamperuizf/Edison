using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Edison.Network
{
    // Helper de red: garantiza el envío/recepción completa de un buffer sobre el NetworkStream
    // de la conexión, sin bloquear un hilo mientras se espera a la red.
    public class NetworkDataHelper
    {
        private readonly NetworkStream _stream;

        public NetworkDataHelper(NetworkStream stream)
        {
            _stream = stream;
        }

        public async Task SendAsync(byte[] data, CancellationToken cancellationToken = default)
        {
            try
            {
                // A diferencia de Socket.Send, WriteAsync no termina hasta escribir todos los
                // bytes (o lanza), así que no hace falta el bucle con offset.
                await _stream.WriteAsync(data, 0, data.Length, cancellationToken);
            }
            catch (IOException ex) when (ex.InnerException is SocketException socketEx)
            {
                throw TraducirErrorDeRed(socketEx);
            }
        }

        public async Task<byte[]> ReceiveAsync(int length, CancellationToken cancellationToken = default)
        {
            byte[] response = new byte[length];
            int offset = 0;

            try
            {
                // ReadAsync puede devolver menos bytes de los pedidos: se acumula el offset
                // hasta completar length.
                while (offset < length)
                {
                    int received = await _stream.ReadAsync(
                        response, offset, length - offset, cancellationToken);

                    // 0 bytes significa que el otro extremo cerró la conexión
                    if (received == 0)
                        throw new SocketException();

                    offset += received;
                }
            }
            catch (IOException ex) when (ex.InnerException is SocketException socketEx)
            {
                throw TraducirErrorDeRed(socketEx);
            }

            return response;
        }

        // NetworkStream envuelve las fallas de red en una IOException con la SocketException
        // adentro. Se vuelve a lanzar como SocketException, igual que con Socket.Send/Receive,
        // porque el servidor atrapa IOException como error de disco en varios handlers y un
        // corte de red no se puede confundir con eso.
        private static SocketException TraducirErrorDeRed(SocketException socketEx)
        {
            return new SocketException((int)socketEx.SocketErrorCode);
        }
    }
}
