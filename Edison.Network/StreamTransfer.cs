namespace Edison.Network;

// Copia una cantidad conocida de bytes sin leer el comienzo de la siguiente trama.
// El tamaño del bloque afecta el uso de memoria, no el formato enviado por TCP.
public static class StreamTransfer
{
    public const int BLOCK_SIZE = 32 * 1024;

    public static async Task CopyExactlyAsync(Stream source, Stream destination, long length,
        CancellationToken cancellationToken = default)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));

        byte[] buffer = new byte[BLOCK_SIZE];
        long remaining = length;

        while (remaining > 0)
        {
            int wanted = (int)Math.Min(buffer.Length, remaining);
            int received = await source.ReadAsync(buffer.AsMemory(0, wanted), cancellationToken);
            if (received == 0)
                throw new EndOfStreamException("La transferencia terminó antes de recibir todos los bytes.");

            await destination.WriteAsync(buffer.AsMemory(0, received), cancellationToken);
            remaining -= received;
        }
    }
}
