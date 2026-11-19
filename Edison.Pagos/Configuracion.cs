using System.Configuration;
using System.Globalization;
using System.Text;
using Edison.Network;

namespace Edison.Pagos;

// Toda la configuración del servidor de pagos, leída una sola vez al arrancar con SettingsManager
// (variables de entorno). Igual que en el servidor principal, si falta una clave o un valor no es
// válido se lanza ConfigurationErrorsException con un mensaje que dice qué corregir.
public sealed class Configuracion
{
    private const int PUERTO_MINIMO = 1;
    private const int PUERTO_MAXIMO = 65535;
    private const int MINUTOS_TOKEN_POR_DEFECTO = 60;

    // HS256 firma con una clave de 256 bits: con menos de 32 bytes la librería la rechaza.
    private const int LARGO_MINIMO_CLAVE_JWT = 32;

    public int Puerto { get; }
    public string CadenaConexion { get; }
    public Uri UrlGrpcServidorPrincipal { get; }
    public byte[] ClaveJwt { get; }
    public TimeSpan DuracionToken { get; }

    private Configuracion(
        int puerto, string cadenaConexion, Uri urlGrpc, byte[] claveJwt, TimeSpan duracionToken)
    {
        Puerto = puerto;
        CadenaConexion = cadenaConexion;
        UrlGrpcServidorPrincipal = urlGrpc;
        ClaveJwt = claveJwt;
        DuracionToken = duracionToken;
    }

    public static Configuracion Leer()
    {
        int puerto = LeerEntero(ConfigKeys.HttpPort, PUERTO_MINIMO, PUERTO_MAXIMO, null);
        string cadenaConexion = SettingsManager.Read(ConfigKeys.DbConnectionString);
        Uri urlGrpc = LeerUrl(ConfigKeys.EdisonGrpcUrl);

        byte[] claveJwt = Encoding.UTF8.GetBytes(SettingsManager.Read(ConfigKeys.JwtClave));
        if (claveJwt.Length < LARGO_MINIMO_CLAVE_JWT)
        {
            throw new ConfigurationErrorsException(
                $"'{ConfigKeys.JwtClave}' debe tener al menos {LARGO_MINIMO_CLAVE_JWT} caracteres.");
        }

        int minutos = LeerEntero(ConfigKeys.JwtMinutos, 1, int.MaxValue, MINUTOS_TOKEN_POR_DEFECTO);

        return new Configuracion(
            puerto, cadenaConexion, urlGrpc, claveJwt, TimeSpan.FromMinutes(minutos));
    }

    private static int LeerEntero(string clave, int minimo, int maximo, int? porDefecto)
    {
        string valor = porDefecto == null
            ? SettingsManager.Read(clave)
            : SettingsManager.Read(clave, porDefecto.Value.ToString(CultureInfo.InvariantCulture));

        if (!int.TryParse(valor, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numero) ||
            numero < minimo || numero > maximo)
        {
            throw new ConfigurationErrorsException(
                $"'{clave}' debe ser un número entero entre {minimo} y {maximo} (valor actual: '{valor}').");
        }

        return numero;
    }

    private static Uri LeerUrl(string clave)
    {
        string valor = SettingsManager.Read(clave);

        if (!Uri.TryCreate(valor, UriKind.Absolute, out Uri? url) ||
            (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            throw new ConfigurationErrorsException(
                $"'{clave}' debe ser una URL http completa (valor actual: '{valor}').");
        }

        return url;
    }
}
