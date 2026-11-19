using System.Threading.Channels;

namespace Edison.Estadisticas;

internal sealed class AvisosModelos
{
    private readonly object _lock = new();
    private readonly Dictionary<Channel<bool>, int> _suscripciones = new();

    public Channel<bool> Suscribir(int idModelo)
    {
        Channel<bool> avisos = Channel.CreateBounded<bool>(1);
        lock (_lock)
        {
            _suscripciones.Add(avisos, idModelo);
        }

        return avisos;
    }

    public void Quitar(Channel<bool> avisos)
    {
        lock (_lock)
        {
            _suscripciones.Remove(avisos);
            avisos.Writer.TryComplete();
        }
    }

    public void Avisar(int idModelo)
    {
        lock (_lock)
        {
            foreach ((Channel<bool> avisos, int modeloSuscrito) in _suscripciones)
            {
                // Un aviso pendiente alcanza para volver a leer el estado más reciente en MySQL.
                if (modeloSuscrito == idModelo)
                    avisos.Writer.TryWrite(true);
            }
        }
    }
}
