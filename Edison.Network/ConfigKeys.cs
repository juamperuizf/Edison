namespace Edison.Network;

public class ConfigKeys
{
    public const string LocalIp = "LocalIp";
    public const string LocalPort = "LocalPort";
    public const string ServerIp = "ServerIp";
    public const string ServerPort = "ServerPort";
    public const string TiempoReservaSegundos = "TiempoReservaSegundos";
    public const string ImagesPath = "ImagesPath";
    public const string ComprobantesPath = "ComprobantesPath";
    public const string DbConnectionString = "DbConnectionString";
    public const string GrpcPort = "GrpcPort";
    public const string HttpPort = "HttpPort";
    public const string RabbitMqHost = "RabbitMqHost";
    public const string RabbitMqPort = "RabbitMqPort";
    public const string RabbitMqUser = "RabbitMqUser";
    public const string RabbitMqPassword = "RabbitMqPassword";
    public const string EstadisticasUrl = "EstadisticasUrl";

    // Servidor de pagos
    public const string EdisonGrpcUrl = "EdisonGrpcUrl";
    public const string JwtClave = "JwtClave";
    public const string JwtMinutos = "JwtMinutos";
    public const string NotificacionesPagoActivas = "NotificacionesPagoActivas";
    public const string WebhookPagosUrl = "WebhookPagosUrl";
    public const string ReintentoNotificacionSegundos = "ReintentoNotificacionSegundos";
    public const string PorcentajeAcreditacion = "PorcentajeAcreditacion";

    // Token compartido entre el servidor de pagos (lo envía) y el principal (lo valida)
    public const string WebhookPagosToken = "WebhookPagosToken";
}
