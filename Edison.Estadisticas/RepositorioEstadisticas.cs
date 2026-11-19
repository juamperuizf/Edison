using Edison.Network.Entities;
using MySqlConnector;

namespace Edison.Estadisticas;

internal sealed record EstadisticasModelo(
    int IdModelo, string NombreModelo, long ReservasConfirmadas, long VentasAcreditadas, decimal TotalFacturado);

internal sealed record ModeloEnRanking(int IdModelo, string NombreModelo, long VentasAcreditadas, decimal TotalFacturado);

internal sealed record EstadisticasGenerales(
    long VentasAcreditadas, decimal TotalFacturado, IReadOnlyList<ModeloEnRanking> Ranking);

internal sealed class RepositorioEstadisticas(string cadenaConexion)
{
    public async Task<EstadisticasModelo?> ObtenerModeloAsync(int idModelo, CancellationToken token)
    {
        const string consulta = """
            SELECT m.id, m.nombre_modelo,
                   (SELECT COUNT(*) FROM reservas
                    WHERE id_modelo_vehiculo = m.id AND estado = @confirmada),
                   (SELECT COUNT(*) FROM ventas WHERE id_modelo_vehiculo = m.id),
                   (SELECT COALESCE(SUM(importe), 0) FROM ventas WHERE id_modelo_vehiculo = m.id)
            FROM modelos m
            WHERE m.id = @idModelo
            """;

        await using MySqlConnection conexion = new(cadenaConexion);
        await conexion.OpenAsync(token);
        using MySqlCommand comando = new(consulta, conexion);
        comando.Parameters.AddWithValue("@idModelo", idModelo);
        comando.Parameters.AddWithValue("@confirmada", nameof(EstadoReserva.Confirmada));

        await using MySqlDataReader lector = await comando.ExecuteReaderAsync(token);
        if (!await lector.ReadAsync(token))
            return null;

        return new EstadisticasModelo(
            lector.GetInt32(0), lector.GetString(1), lector.GetInt64(2), lector.GetInt64(3), lector.GetDecimal(4));
    }

    public async Task<EstadisticasGenerales> ObtenerGeneralesAsync(
        DateOnly? desde, DateOnly? hasta, int? top, CancellationToken token)
    {
        // Totales y ranking salen de la misma consulta, aun cuando llegan ventas concurrentes.
        const string consulta = """
            SELECT id_modelo_vehiculo, MAX(nombre_modelo), COUNT(*) AS cantidad, SUM(importe)
            FROM ventas
            WHERE (@desde IS NULL OR fecha_pago_utc >= @desde)
              AND (@hasta IS NULL OR fecha_pago_utc <= @hasta)
            GROUP BY id_modelo_vehiculo
            ORDER BY cantidad DESC, id_modelo_vehiculo ASC
            """;

        await using MySqlConnection conexion = new(cadenaConexion);
        await conexion.OpenAsync(token);
        using MySqlCommand comando = new(consulta, conexion);
        comando.Parameters.AddWithValue("@desde", desde?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        comando.Parameters.AddWithValue("@hasta", hasta?.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc));

        long ventas = 0;
        decimal facturacion = 0;
        List<ModeloEnRanking> ranking = new();

        await using MySqlDataReader lector = await comando.ExecuteReaderAsync(token);
        while (await lector.ReadAsync(token))
        {
            long unidades = lector.GetInt64(2);
            decimal importe = lector.GetDecimal(3);
            ventas += unidades;
            facturacion += importe;

            if (!top.HasValue || ranking.Count < top.Value)
                ranking.Add(new ModeloEnRanking(lector.GetInt32(0), lector.GetString(1), unidades, importe));
        }

        return new EstadisticasGenerales(ventas, facturacion, ranking);
    }
}
