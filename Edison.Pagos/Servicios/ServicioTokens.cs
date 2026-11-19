using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Edison.Pagos.Servicios;

// Emite los JWT del login (CWP1). La autenticación es stateless: el servidor no guarda sesiones.
// Todo lo que necesita saber (quién es el usuario y hasta cuándo vale el token) viaja dentro del
// token, firmado con una clave que solo conoce el servidor. En cada request se verifica la firma
// y el vencimiento, sin consultar ningún estado.
public sealed class ServicioTokens
{
    // Quién emite el token y para quién es. Se validan al recibirlo.
    public const string EMISOR = "edison-pagos";

    // Claim estándar donde va el nombre de usuario ("subject").
    public const string CLAIM_USUARIO = JwtRegisteredClaimNames.Sub;

    private readonly SymmetricSecurityKey _clave;
    private readonly TimeSpan _duracion;

    public ServicioTokens(Configuracion configuracion)
    {
        _clave = new SymmetricSecurityKey(configuracion.ClaveJwt);
        _duracion = configuracion.DuracionToken;
    }

    public SymmetricSecurityKey Clave => _clave;

    public (string Token, DateTime ExpiraUtc) Emitir(string nombreUsuario)
    {
        DateTime expiraUtc = DateTime.UtcNow.Add(_duracion);

        SecurityTokenDescriptor descripcion = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(new[] { new Claim(CLAIM_USUARIO, nombreUsuario) }),
            Issuer = EMISOR,
            Audience = EMISOR,
            Expires = expiraUtc,
            SigningCredentials = new SigningCredentials(_clave, SecurityAlgorithms.HmacSha256)
        };

        return (new JsonWebTokenHandler().CreateToken(descripcion), expiraUtc);
    }
}
