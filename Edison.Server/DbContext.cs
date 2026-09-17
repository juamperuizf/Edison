using System.Collections.Generic;
using Edison.Network.Entities;

namespace Edison.Server
{
    // Singleton thread-safe que mantiene el estado del servidor en memoria
    public class DbContext
    {
        private static readonly object _padlock = new object();
        private static DbContext? _instance;

        public List<Usuario> Usuarios { get; set; }
        public List<ModeloVehiculo> ModelosVehiculo { get; set; }
        public List<Reserva> Reservas { get; set; }
        public List<ActividadHistorial> Historial { get; set; }

        private DbContext()
        {
            Usuarios = new List<Usuario>();
            ModelosVehiculo = new List<ModeloVehiculo>();
            Reservas = new List<Reserva>();
            Historial = new List<ActividadHistorial>();
        }

        public static DbContext Instance
        {
            get
            {
                lock (_padlock)
                {
                    if (_instance == null)
                    {
                        _instance = new DbContext();
                    }

                    return _instance;
                }
            }
        }
    }
}
