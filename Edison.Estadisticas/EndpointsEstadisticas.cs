using System.Globalization;
using Edison.Network.Estadisticas;

namespace Edison.Estadisticas;

internal static class EndpointsEstadisticas
{
    public static async Task<IResult> PorModeloAsync(
        int id, RepositorioEstadisticas repositorio, CancellationToken token)
    {
        if (id <= 0)
            return Results.BadRequest(new { error = "El ID del modelo debe ser positivo." });

        EstadisticasModelo? estadisticas = await repositorio.ObtenerModeloAsync(id, token);
        return estadisticas == null
            ? Results.NotFound(new { error = "No existe un modelo con ese ID." })
            : Results.Ok(estadisticas);
    }

    public static async Task<IResult> GeneralesAsync(
        string? desde, string? hasta, int? top, RepositorioEstadisticas repositorio, CancellationToken token)
    {
        DateOnly? fechaDesde;
        DateOnly? fechaHasta;
        try
        {
            fechaDesde = LeerFecha(desde);
            fechaHasta = LeerFecha(hasta);
        }
        catch (FormatException)
        {
            return Results.BadRequest(new { error = "Usá fechas con formato yyyy-MM-dd." });
        }

        if (fechaDesde > fechaHasta)
            return Results.BadRequest(new { error = "La fecha desde debe ser anterior o igual a hasta." });
        if (top <= 0)
            return Results.BadRequest(new { error = "El valor de top debe ser mayor que cero." });

        EstadisticasGenerales estadisticas = await repositorio.ObtenerGeneralesAsync(fechaDesde, fechaHasta, top, token);
        return Results.Ok(estadisticas);
    }

    private static DateOnly? LeerFecha(string? fecha)
    {
        return fecha == null ? null : DateOnly.ParseExact(fecha, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
