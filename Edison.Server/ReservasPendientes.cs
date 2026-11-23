using Edison.Network.Entities;
using Edison.Network.Eventos;
using MySqlConnector;

namespace Edison.Server;

// Una tarea por reserva Pendiente: espera el tiempo de resolución y después la confirma o la rechaza.
// Cada espera tiene su propio CancellationTokenSource, así que cancelar una Pendiente cancela su
// espera con el token y la reserva ya no se resuelve (antes un timer revisaba todas cada segundo y
// solo salteaba las que ya no estaban Pendientes).
//
// El CTS de cada reserva está vinculado al token de apagado: 'q' en la consola corta también estas
// esperas y el servidor se detiene enseguida, sin esperar el tiempo de resolución. La reserva queda
// Pendiente y se reprograma al volver a arrancar (ver Program.Main).
//
// Como todas esperan el mismo tiempo, se resuelven en el orden en que se pidieron: si dos compiten
// por la última unidad, se la lleva la más vieja. Con pedidos separados por pocos milisegundos los
// temporizadores pueden despertar en cualquier orden.
public sealed class ReservasPendientes
{
    private static readonly TimeSpan ESPERA_REINTENTO = TimeSpan.FromSeconds(5);

    private readonly TimeSpan _tiempoResolucion;
    private readonly GeneradorComprobantes _comprobantes;
    private readonly PublicadorEventos _eventos;
    private readonly CancellationToken _apagado;

    // Protege los dos diccionarios. Adentro del lock no hay await: se usa solo para registrar,
    // buscar y quitar entradas.
    private readonly object _lock = new object();
    private readonly Dictionary<int, CancellationTokenSource> _cancelaciones =
        new Dictionary<int, CancellationTokenSource>();
    private readonly Dictionary<int, Task> _tareasEnCurso = new Dictionary<int, Task>();

    public ReservasPendientes(
        TimeSpan tiempoResolucion, GeneradorComprobantes comprobantes, PublicadorEventos eventos, CancellationToken apagado)
    {
        _tiempoResolucion = tiempoResolucion;
        _comprobantes = comprobantes;
        _eventos = eventos;
        _apagado = apagado;
    }

    // Para una reserva recién hecha: espera el tiempo de resolución completo.
    public void Programar(int idReserva)
    {
        Programar(idReserva, _tiempoResolucion);
    }

    public void Programar(int idReserva, TimeSpan espera)
    {
        CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(_apagado);

        // Se registra antes de arrancar la tarea: una cancelación que llegue enseguida ya lo encuentra.
        lock (_lock)
        {
            _cancelaciones[idReserva] = cts;
        }

        // Llamar al método async ya pone en marcha la espera, sin ocupar un hilo.
        Task tarea = EsperarYResolverAsync(idReserva, espera, cts);

        // Con espera cero (o con el apagado ya pedido) la tarea puede terminar en otro hilo antes de
        // llegar acá: si su finally ya sacó el CTS, no se guarda (quedaría para siempre en la lista).
        // Si todavía no corrió, el finally la saca después, porque toma el mismo lock.
        lock (_lock)
        {
            if (_cancelaciones.TryGetValue(idReserva, out CancellationTokenSource? registrado) && registrado == cts)
            {
                _tareasEnCurso[idReserva] = tarea;
            }
        }
    }

    // Todas las excepciones se atrapan acá: la tarea siempre termina bien, así el
    // EsperarTodasAsync del apagado no falla.
    private async Task EsperarYResolverAsync(int idReserva, TimeSpan espera, CancellationTokenSource cts)
    {
        try
        {
            // ForceYielding: lo que sigue a la espera corre siempre en el pool, nunca adentro de
            // cts.Cancel(). Sin esto, Cancelar podría ejecutar el catch y el finally de esta tarea en
            // su propio hilo, mientras tiene el lock tomado, y liberar el CTS en medio de su Cancel.
            await Task.Delay(espera, cts.Token).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

            // Si la cancelaron justo después de la espera, ResolverReservaAsync la encuentra Cancelada
            // y devuelve Fallo sin tocar nada: el estado lo decide DbContext, no el token.
            Resultado<Reserva> r = await ResolverAsync(idReserva, cts.Token);

            if (r.Ok && r.Valor!.Estado == EstadoReserva.Confirmada)
            {
                Reserva reserva = r.Valor;
                await _eventos.PublicarAsync(TopologiaEventos.ReservaConfirmada,
                    new DatosReserva(reserva.Id, reserva.IdModeloVehiculo), reserva.UltimaActualizacion);
                Console.WriteLine($"Reserva #{idReserva}: confirmada, se genera el comprobante.");
                await _comprobantes.GenerarAsync(reserva);
            }
            else if (r.Ok)
            {
                Console.WriteLine($"Reserva #{idReserva}: rechazada.");
            }
        }
        catch (OperationCanceledException)
        {
            if (_apagado.IsCancellationRequested)
            {
                Console.WriteLine($"Reserva #{idReserva}: espera cortada por apagado del servidor (queda Pendiente).");
            }
            else
            {
                Console.WriteLine($"Reserva #{idReserva}: cancelada, no se resuelve.");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error resolviendo la reserva #{idReserva}: {ex.Message}");
        }
        finally
        {
            lock (_lock)
            {
                _cancelaciones.Remove(idReserva);
                _tareasEnCurso.Remove(idReserva);
            }

            // Fuera del lock: ya nadie puede encontrarlo en el diccionario para cancelarlo.
            cts.Dispose();
        }
    }

    // Si la base falla, la reserva sigue Pendiente: se vuelve a intentar hasta resolverla, en vez de
    // dejarla así hasta el próximo arranque. Cancelar la reserva o apagar el servidor corta la espera.
    private static async Task<Resultado<Reserva>> ResolverAsync(int idReserva, CancellationToken token)
    {
        Resultado<Reserva>? resultado = null;

        while (resultado == null)
        {
            try
            {
                resultado = await DbContext.Instance.ResolverReservaAsync(idReserva);
            }
            catch (MySqlException ex)
            {
                Console.WriteLine($"No se pudo resolver la reserva #{idReserva}, se vuelve a intentar: {ex.Message}");
                await Task.Delay(ESPERA_REINTENTO, token).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            }
        }

        return resultado;
    }

    // Si la reserva ya no está en el diccionario (se resolvió, o estaba Confirmada) no hay nada que
    // cancelar. Cancel va adentro del lock para que el finally de la tarea no lo libere en el medio.
    public void Cancelar(int idReserva)
    {
        lock (_lock)
        {
            if (_cancelaciones.TryGetValue(idReserva, out CancellationTokenSource? cts))
            {
                cts.Cancel();
            }
        }
    }

    public Task EsperarTodasAsync()
    {
        List<Task> copia;

        lock (_lock)
        {
            copia = _tareasEnCurso.Values.ToList();
        }

        return Task.WhenAll(copia);
    }
}
