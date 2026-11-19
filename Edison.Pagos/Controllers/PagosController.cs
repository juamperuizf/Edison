using Edison.Pagos.Dominio;
using Edison.Pagos.Dtos;
using Edison.Pagos.Servicios;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Edison.Pagos.Controllers;

[ApiController]
[Authorize]
[Route("api/pagos")]
public sealed class PagosController : ControladorBase
{
    private readonly ServicioPagos _pagos;

    public PagosController(ServicioPagos pagos)
    {
        _pagos = pagos;
    }

    // SGP1: solicitar el pago de una reserva confirmada propia. Responde 201 con el pago Pendiente.
    [HttpPost]
    public async Task<IActionResult> Registrar([FromBody] SolicitudPagoDto solicitud)
    {
        Respuesta<Pago> respuesta = await _pagos.RegistrarAsync(NombreUsuario, solicitud.IdReserva);

        if (!respuesta.Ok)
        {
            return Error(respuesta);
        }

        PagoDto pago = PagoDto.Desde(respuesta.Valor!);
        return CreatedAtAction(nameof(Obtener), new { id = pago.Id }, pago);
    }

    // CWP4: pagos realizados por el usuario autenticado, del más nuevo al más viejo.
    [HttpGet]
    public async Task<IActionResult> ListarMisPagos()
    {
        List<Pago> pagos = await _pagos.ListarDeUsuarioAsync(NombreUsuario);
        return Ok(pagos.Select(PagoDto.Desde));
    }

    // SGP3: estado de un pago propio.
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Obtener(int id)
    {
        Respuesta<Pago> respuesta = await _pagos.ObtenerAsync(NombreUsuario, id);

        return respuesta.Ok
            ? Ok(PagoDto.Desde(respuesta.Valor!))
            : Error(respuesta);
    }
}
