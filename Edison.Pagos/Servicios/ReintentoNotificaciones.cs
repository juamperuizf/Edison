using Edison.Pagos.Datos;
using Edison.Pagos.Dominio;
using MySqlConnector;

namespace Edison.Pagos.Servicios;

// Tarea en segundo plano (SGP4): cada cierto tiempo busca pagos acreditados que el servidor
// principal todavía no confirmó y vuelve a notificarlos. Cubre dos casos:
//   - el servidor principal estaba caído cuando se acreditó el pago;
//   - las notificaciones estaban desactivadas y se volvieron a activar.
//
// Reintentar es seguro porque el webhook del servidor principal es idempotente: si la primera
// notificación en realidad había llegado, la segunda devuelve la misma venta y no crea otra.
//
// BackgroundService es la forma de ASP.NET de correr una tarea junto al servidor web: arranca con
// la aplicación y recibe un token que se cancela al apagarla. No usa la clase Thread.
public sealed class ReintentoNotificaciones : BackgroundService
{
    private readonly RepositorioPagos _repositorio;
    private readonly NotificadorPagos _notificador;
    private readonly Configuracion _configuracion;

    // Pagos cuya notificación el servidor principal rechazó (por ejemplo, la reserva ya no estaba
    // confirmada). Repetirla daría siempre el mismo rechazo, así que no se insiste hasta reiniciar.
    private readonly HashSet<int> _rechazados = new HashSet<int>();

    public ReintentoNotificaciones(
        RepositorioPagos repositorio, NotificadorPagos notificador, Configuracion configuracion)
    {
        _repositorio = repositorio;
        _notificador = notificador;
        _configuracion = configuracion;
    }

    protected override async Task ExecuteAsync(CancellationToken apagado)
    {
        if (!_configuracion.NotificacionesActivas)
        {
            return;
        }

        // PeriodicTimer espera de forma asincrónica: entre una vuelta y otra no ocupa ningún hilo.
        using PeriodicTimer reloj = new PeriodicTimer(_configuracion.IntervaloReintento);

        try
        {
            do
            {
                await ReintentarPendientesAsync(apagado);
            }
            while (await reloj.WaitForNextTickAsync(apagado));
        }
        catch (OperationCanceledException)
        {
            // Apagado del servidor: se corta la espera y la tarea termina.
        }
    }

    private async Task ReintentarPendientesAsync(CancellationToken apagado)
    {
        try
        {
            foreach (Pago pago in await _repositorio.ListarAcreditadosSinNotificarAsync())
            {
                if (_rechazados.Contains(pago.Id))
                {
                    continue;
                }

                if (await _notificador.NotificarAsync(pago, apagado) == ResultadoNotificacion.Rechazada)
                {
                    _rechazados.Add(pago.Id);
                }
            }
        }
        catch (MySqlException ex)
        {
            // Una falla de la base no tiene que tirar abajo la tarea: se prueba en la próxima vuelta.
            Console.WriteLine($"No se pudieron revisar las notificaciones pendientes: {ex.Message}");
        }
    }
}
