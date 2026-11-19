using Edison.Pagos.Catalogo;
using Edison.Pagos.Dtos;
using Edison.Pagos.Servicios;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Edison.Pagos.Controllers;

// CWP1: login y logout stateless. Una "sesión" acá es solo un token: el servidor no guarda nada.
[ApiController]
[Route("api/sesiones")]
public sealed class SesionesController : ControladorBase
{
    private readonly ClienteEdison _edison;
    private readonly ServicioTokens _tokens;

    public SesionesController(ClienteEdison edison, ServicioTokens tokens)
    {
        _edison = edison;
        _tokens = tokens;
    }

    // Login. Los usuarios y contraseñas son los mismos del cliente de consola: los valida el
    // servidor principal por gRPC, el servidor de pagos no guarda credenciales.
    [HttpPost]
    [AllowAnonymous]
    public async Task<IActionResult> Crear([FromBody] CredencialesDto credenciales)
    {
        if (string.IsNullOrWhiteSpace(credenciales.Usuario) ||
            string.IsNullOrEmpty(credenciales.Contrasena))
        {
            return BadRequest(new ErrorDto("Se requieren usuario y contraseña."));
        }

        if (!await _edison.ValidarCredencialesAsync(credenciales.Usuario, credenciales.Contrasena))
        {
            return Unauthorized(new ErrorDto("Usuario o contraseña incorrectos."));
        }

        (string token, DateTime expiraUtc) = _tokens.Emitir(credenciales.Usuario);
        CookieOptions cookie = WebSocketCatalogo.OpcionesCookie(Request);
        cookie.Expires = expiraUtc;
        Response.Cookies.Append(WebSocketCatalogo.CookieJwt, token, cookie);
        return Ok(new SesionDto(token, credenciales.Usuario, expiraUtc));
    }

    // Logout. Como no hay sesión guardada en el servidor, no hay nada que borrar acá: cerrar sesión
    // es que el cliente descarte su token. El endpoint existe para que el cliente tenga una
    // operación explícita de logout y para confirmar que el token que tenía era válido. El token
    // descartado deja de servir solo, cuando vence.
    [HttpDelete]
    [Authorize]
    public IActionResult Cerrar()
    {
        Response.Cookies.Delete(WebSocketCatalogo.CookieJwt, WebSocketCatalogo.OpcionesCookie(Request));
        return NoContent();
    }
}
