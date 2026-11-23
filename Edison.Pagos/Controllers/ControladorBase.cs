using Edison.Pagos.Dominio;
using Edison.Pagos.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace Edison.Pagos.Controllers;

// Lo que comparten todos los controladores: de dónde sale el usuario y cómo se responde un error.
public abstract class ControladorBase : ControllerBase
{
    // El usuario sale siempre del token validado, nunca del cuerpo ni de la URL: así nadie puede
    // operar en nombre de otro cambiando un parámetro.
    protected string NombreUsuario => User.Identity!.Name!;

    protected IActionResult Error<T>(Respuesta<T> respuesta)
    {
        ErrorDto cuerpo = new ErrorDto(respuesta.Mensaje);

        return respuesta.Error == TipoError.NoEncontrado
            ? NotFound(cuerpo)
            : Conflict(cuerpo);
    }
}
