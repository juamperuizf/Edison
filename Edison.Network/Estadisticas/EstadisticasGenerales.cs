namespace Edison.Network.Estadisticas;

public sealed record ModeloEnRanking(int IdModelo, string NombreModelo, long VentasAcreditadas, decimal TotalFacturado);

public sealed record EstadisticasGenerales(
    long VentasAcreditadas, decimal TotalFacturado, IReadOnlyList<ModeloEnRanking> Ranking);
