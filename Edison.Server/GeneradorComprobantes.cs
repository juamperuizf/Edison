using System.Globalization;
using Edison.Network.Entities;

namespace Edison.Server;

// Escribe el comprobante de una reserva confirmada. Está separado de ReservasPendientes para que el
// manejo de archivos no se mezcle con la lógica de reservas (responsabilidad única).
public sealed class GeneradorComprobantes
{
    private const string FORMATO_FECHA = "dd/MM/yyyy HH:mm:ss";

    private readonly string _carpeta;

    public GeneradorComprobantes(string carpeta)
    {
        _carpeta = carpeta;
    }

    // Texto plano, un dato por línea. Un problema de disco se informa y no se lanza: la reserva ya
    // quedó confirmada en DbContext y no tener el archivo no la deshace.
    public async Task GenerarAsync(Reserva reserva)
    {
        string ruta = Path.Combine(_carpeta, $"comprobante-reserva-{reserva.Id}.txt");

        string contenido = string.Join(Environment.NewLine,
            "Comprobante de reserva",
            $"Número de reserva: {reserva.Id}",
            $"Usuario: {reserva.NombreUsuario}",
            $"Modelo: {reserva.NombreModelo}",
            $"Fecha de solicitud: {reserva.FechaSolicitud.ToString(FORMATO_FECHA, CultureInfo.InvariantCulture)}",
            $"Fecha de confirmación: {reserva.UltimaActualizacion.ToString(FORMATO_FECHA, CultureInfo.InvariantCulture)}",
            $"Estado: {reserva.Estado}",
            string.Empty);

        try
        {
            Directory.CreateDirectory(_carpeta);

            // Sin indicar codificación, WriteAllTextAsync escribe UTF-8 sin BOM.
            await File.WriteAllTextAsync(ruta, contenido);
        }
        catch (IOException ex)
        {
            Console.WriteLine($"No se pudo escribir el comprobante de la reserva #{reserva.Id}: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.WriteLine($"No hay permiso para escribir el comprobante de la reserva #{reserva.Id}: {ex.Message}");
        }
    }
}
