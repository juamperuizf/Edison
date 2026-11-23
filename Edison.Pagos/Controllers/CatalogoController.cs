using Edison.Pagos.Dominio;
using Edison.Pagos.Dtos;
using Edison.Pagos.Servicios;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Edison.Pagos.Controllers;

// Datos que son del servidor principal y que el cliente web necesita ver. El servidor de pagos es
// la única API del cliente web, así que los pide por gRPC y los devuelve como JSON.
[ApiController]
[Authorize]
public sealed class CatalogoController : ControladorBase
{
    private readonly ClienteEdison _edison;
    private readonly ServicioPagos _pagos;

    public CatalogoController(ClienteEdison edison, ServicioPagos pagos)
    {
        _edison = edison;
        _pagos = pagos;
    }

    // CWP2: catálogo de modelos con nombre, precio y unidades disponibles.
    [HttpGet("api/modelos")]
    public async Task<IActionResult> ListarModelos()
    {
        return Ok(await _edison.ListarModelosAsync());
    }

    // Reservas del usuario autenticado, para elegir cuál pagar (CWP4).
    [HttpGet("api/reservas")]
    public async Task<IActionResult> ListarMisReservas()
    {
        return Ok(await _edison.ListarReservasDeUsuarioAsync(NombreUsuario));
    }

    // SGP3: pagos asociados a una reserva propia.
    [HttpGet("api/reservas/{idReserva:int}/pagos")]
    public async Task<IActionResult> ListarPagosDeReserva(int idReserva)
    {
        Respuesta<List<Pago>> respuesta = await _pagos.ListarDeReservaAsync(NombreUsuario, idReserva);

        return respuesta.Ok
            ? Ok(respuesta.Valor!.Select(PagoDto.Desde))
            : Error(respuesta);
    }
}
