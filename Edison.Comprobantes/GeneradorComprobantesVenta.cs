using System.Globalization;
using Edison.Network.Eventos;

namespace Edison.Comprobantes;

internal sealed class GeneradorComprobantesVenta
{
    private readonly string _carpeta;

    public GeneradorComprobantesVenta(string carpeta)
    {
        _carpeta = carpeta;
    }

    // Devuelve false si la venta ya tiene un comprobante completo.
    public async Task<bool> GenerarAsync(DatosVenta venta, DateTimeOffset fechaPago, CancellationToken token)
    {
        Directory.CreateDirectory(_carpeta);
        string destino = Path.Combine(_carpeta, $"comprobante-venta-{venta.IdVenta}.txt");
        if (File.Exists(destino))
            return false;

        string temporal = destino + "." + Guid.NewGuid().ToString("N") + ".part";
        string fecha = fechaPago.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
        string importe = venta.Importe.ToString(CultureInfo.InvariantCulture);
        string contenido = string.Join(Environment.NewLine,
            "Comprobante de venta",
            $"Número de venta: {venta.IdVenta}",
            $"Número de reserva: {venta.IdReserva}",
            $"Número de pago: {venta.IdPago}",
            $"Modelo: {venta.NombreModelo} (ID {venta.IdModelo})",
            $"Comprador: {venta.Comprador}",
            $"Importe: {importe}",
            $"Fecha de pago: {fecha}",
            string.Empty);

        try
        {
            await File.WriteAllTextAsync(temporal, contenido, token);
            // Se publica el archivo completo. Si otra instancia terminó antes, se conserva su archivo.
            File.Move(temporal, destino);
            return true;
        }
        catch (IOException) when (File.Exists(destino))
        {
            return false;
        }
        finally
        {
            File.Delete(temporal);
        }
    }
}
