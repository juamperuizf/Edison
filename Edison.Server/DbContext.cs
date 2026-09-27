using System;
using System.Collections.Generic;
using System.Linq;
using Edison.Network;
using Edison.Network.Entities;

namespace Edison.Server
{
    // Singleton thread-safe que mantiene el estado del servidor en memoria.
    // Toda la mutua exclusión queda encapsulada acá: cada método público hace su propio lock(_padlock),
    // las listas son privadas y nunca salen del objeto sin copiarse.
    public sealed class DbContext
    {
        private static readonly object _padlock = new object();
        private static DbContext? _instance;

        private readonly List<Usuario> _usuarios = new List<Usuario>();
        private readonly List<ModeloVehiculo> _modelosVehiculo = new List<ModeloVehiculo>();
        private readonly List<Reserva> _reservas = new List<Reserva>();
        private readonly List<ActividadHistorial> _historialActividades = new List<ActividadHistorial>();

        // Contadores que solo crecen: a diferencia de Max(id) + 1, no reusan un id ya entregado
        // cuando se borra el elemento que tenía el id más alto. Se leen e incrementan siempre
        // dentro de _padlock.
        private int _proximoIdModelo = 1;
        private int _proximoIdReserva = 1;
        private int _proximoIdActividad = 1;

        private DbContext()
        {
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

        // Devuelve true si NombreUsuario/Contrasena coinciden. Devuelve bool y no el Usuario guardado
        // para no sacar referencias de la lista compartida fuera del lock (mismo criterio que
        // ObtenerListadoVehiculos). Deja registro en el historial cuando el login es exitoso.
        public bool ValidarLogin(string nombreUsuario, string contrasena)
        {
            lock (_padlock)
            {
                bool valido = _usuarios.Any(u =>
                    u.NombreUsuario == nombreUsuario && u.Contrasena == contrasena);

                if (valido)
                {
                    RegistrarActividad(nombreUsuario, TipoActividad.InicioSesion, "Inicio de sesión");
                }

                return valido;
            }
        }

        // Devuelve false si el nombre de usuario ya existe (la comparación distingue mayúsculas).
        // El Usuario se crea acá adentro: nadie de afuera tiene una referencia al objeto guardado.
        public bool RegistrarUsuario(string nombreUsuario, string contrasena)
        {
            lock (_padlock)
            {
                if (_usuarios.Any(u => u.NombreUsuario == nombreUsuario))
                {
                    return false;
                }

                _usuarios.Add(new Usuario(nombreUsuario, contrasena));
                return true;
            }
        }

        // Asigna Id, creador y unidades iniciales, agrega el modelo y deja registro en el historial.
        // El creador sale de la sesión del servidor: lo que haya mandado el cliente en
        // CreadoPorUsuario se pisa, porque si no cualquiera podría crear modelos a nombre de otro.
        public ModeloVehiculo? AgregarModeloVehiculo(
            ModeloVehiculo modelo,
            string creadoPorUsuario)
        {
            lock (_padlock)
            {
                bool nombreRepetido = _modelosVehiculo.Any(m =>
                    string.Equals(
                        m.NombreModelo,
                        modelo.NombreModelo,
                        StringComparison.OrdinalIgnoreCase));

                if (nombreRepetido)
                {
                    return null;
                }

                modelo.Id = _proximoIdModelo++;
                modelo.CreadoPorUsuario = creadoPorUsuario;
                modelo.UnidadesDisponibles = modelo.StockInicial;
                modelo.UnidadesReservadas = 0;

                _modelosVehiculo.Add(modelo);

                RegistrarActividad(
                    modelo.CreadoPorUsuario,
                    TipoActividad.VehiculoCreado,
                    $"Alta de modelo {modelo.NombreModelo}");

                return modelo;
            }
        }

        // Arma el listado (un ModeloVehiculo.Serialize() por línea, igual formato que antes) dentro
        // del lock. Antes se devolvían los mismos objetos ModeloVehiculo que muta el resto de los
        // métodos y se serializaban afuera del lock, así que un hilo podía leer un modelo a medio
        // modificar (por ejemplo, mientras se confirma una reserva).
        public string ObtenerListadoVehiculos()
        {
            lock (_padlock)
            {
                return string.Join("\n", _modelosVehiculo.Select(m => m.Serialize()));
            }
        }
        // Devuelve solamente las actividades del usuario autenticado.
        // Se serializa dentro del lock porque la lista es compartida.
        public string ObtenerHistorialDeUsuario(string nombreUsuario)
        {
            lock (_padlock)
            {
                return string.Join(ProtocolConstants.LINE_SEPARATOR,
                    _historialActividades
                        .Where(a => a.NombreUsuario == nombreUsuario)
                        .OrderByDescending(a => a.Id)
                        .Select(a => a.Serialize()));
            }
        }
        
        // Reservas del usuario (CR9), de la más vieja a la más nueva, una Reserva.Serialize() por
        // línea. Se serializa dentro del lock por el mismo motivo que ObtenerListadoVehiculos: el
        // hilo de fondo cambia Estado y UltimaActualizacion de estas mismas reservas al procesarlas.
        public string ObtenerReservasDeUsuario(string nombreUsuario)
        {
            lock (_padlock)
            {
                return string.Join(ProtocolConstants.LINE_SEPARATOR, _reservas
                    .Where(r => r.NombreUsuario == nombreUsuario)
                    .OrderBy(r => r.FechaSolicitud)
                    .Select(r => r.Serialize()));
            }
        }

        // Crea la reserva en estado Pendiente sin tocar UnidadesDisponibles/UnidadesReservadas (CR5):
        // el stock se descuenta recién al confirmarse, no al pedir. Devuelve null (con el motivo en
        // mensajeError) si el modelo no existe o no tiene unidades disponibles en este momento; esto
        // es solo un filtro de admisión, no reserva el cupo, así que dos pedidos concurrentes pueden
        // quedar Pendientes por la misma última unidad y se resuelven al procesarse (ver
        // ProcesarReservasPendientes).
        // Devuelve la reserva ya serializada (Reserva.Serialize()) y no el objeto: el que queda en
        // _reservas lo modifica el hilo de fondo al confirmarla o rechazarla, así que serializarlo
        // afuera del lock podría leer Estado y UltimaActualizacion a medio cambiar.
        public string? Reservar(string nombreUsuario, int idModeloVehiculo, out string mensajeError)
        {
            lock (_padlock)
            {
                mensajeError = string.Empty;

                ModeloVehiculo? modelo = _modelosVehiculo.FirstOrDefault(m => m.Id == idModeloVehiculo);

                if (modelo == null)
                {
                    mensajeError = "El modelo no existe.";
                    return null;
                }

                if (modelo.UnidadesDisponibles <= 0)
                {
                    mensajeError = "No hay unidades disponibles para reservar.";
                    return null;
                }

                DateTime ahora = DateTime.Now;
                int idReserva = _proximoIdReserva++;
                Reserva reserva = new Reserva(
                    idReserva, nombreUsuario, idModeloVehiculo, modelo.NombreModelo, ahora, ahora, EstadoReserva.Pendiente);

                _reservas.Add(reserva);

                RegistrarActividad(nombreUsuario, TipoActividad.ReservaHecha,
                    $"Reserva del modelo {modelo.NombreModelo}");

                return reserva.Serialize();
            }
        }

        // Llamado periódicamente por el hilo de fondo del servidor (CR5). Resuelve las reservas
        // Pendientes que ya cumplieron 'tiempoResolucion' desde su FechaSolicitud, en ese orden
        // (las más viejas primero), para que la última unidad disponible se la lleve la reserva
        // más antigua entre las que compiten por el mismo modelo.
        public void ProcesarReservasPendientes(TimeSpan tiempoResolucion)
        {
            lock (_padlock)
            {
                DateTime ahora = DateTime.Now;

                List<Reserva> pendientes = _reservas
                    .Where(r => r.Estado == EstadoReserva.Pendiente)
                    .OrderBy(r => r.FechaSolicitud)
                    .ToList();

                foreach (Reserva reserva in pendientes)
                {
                    if (ahora - reserva.FechaSolicitud < tiempoResolucion)
                    {
                        continue;
                    }

                    ModeloVehiculo? modelo = _modelosVehiculo.FirstOrDefault(m => m.Id == reserva.IdModeloVehiculo);

                    if (modelo != null && modelo.UnidadesDisponibles > 0)
                    {
                        modelo.UnidadesDisponibles--;
                        modelo.UnidadesReservadas++;

                        reserva.Estado = EstadoReserva.Confirmada;
                        reserva.UltimaActualizacion = DateTime.Now;

                        RegistrarActividad(reserva.NombreUsuario, TipoActividad.ReservaConfirmada,
                            $"Reserva #{reserva.Id} del modelo {reserva.NombreModelo} confirmada");
                    }
                    else
                    {
                        string motivo = modelo == null ? "el modelo ya no existe" : "sin unidades disponibles";

                        reserva.Estado = EstadoReserva.Rechazada;
                        reserva.UltimaActualizacion = DateTime.Now;

                        RegistrarActividad(reserva.NombreUsuario, TipoActividad.ReservaRechazada,
                            $"Reserva #{reserva.Id} rechazada: {motivo}");
                    }
                }
            }
        }

        // Cancela una reserva del usuario (CR6). Se puede cancelar si está Pendiente o Confirmada:
        // - Pendiente → Cancelada: el stock no se toca porque todavía no se había descontado.
        // - Confirmada → Cancelada: la unidad vuelve al modelo y queda disponible para otra reserva
        //   (si el modelo ya no existiera, se cancela igual sin tocar stock).
        // Un id inexistente y una reserva de otro usuario dan el mismo mensaje, para no revelar que
        // existen reservas ajenas. Devuelve la reserva serializada dentro del lock, igual que Reservar.
        //
        // No hay condición de carrera con el hilo de fondo: este método y ProcesarReservasPendientes
        // toman el mismo _padlock. O se cancela primero una Pendiente (y el timer ya no la procesa,
        // porque solo mira Pendientes), o el timer la confirma primero y la cancelación la encuentra
        // Confirmada y devuelve la unidad. Nunca se ve un estado intermedio.
        public string? CancelarReserva(string nombreUsuario, int idReserva, out string mensajeError)
        {
            lock (_padlock)
            {
                mensajeError = string.Empty;

                Reserva? reserva = _reservas.FirstOrDefault(r =>
                    r.Id == idReserva && r.NombreUsuario == nombreUsuario);

                if (reserva == null)
                {
                    mensajeError = "No existe una reserva con ese id para tu usuario.";
                    return null;
                }

                if (reserva.Estado == EstadoReserva.Rechazada)
                {
                    mensajeError = "No se puede cancelar una reserva rechazada.";
                    return null;
                }

                if (reserva.Estado == EstadoReserva.Cancelada)
                {
                    mensajeError = "La reserva ya estaba cancelada.";
                    return null;
                }

                if (reserva.Estado == EstadoReserva.Confirmada)
                {
                    ModeloVehiculo? modelo = _modelosVehiculo.FirstOrDefault(m => m.Id == reserva.IdModeloVehiculo);

                    if (modelo != null)
                    {
                        modelo.UnidadesDisponibles++;
                        modelo.UnidadesReservadas--;
                    }
                }

                reserva.Estado = EstadoReserva.Cancelada;
                reserva.UltimaActualizacion = DateTime.Now;

                RegistrarActividad(nombreUsuario, TipoActividad.ReservaCancelada,
                    $"Reserva #{reserva.Id} del modelo {reserva.NombreModelo} cancelada");

                return reserva.Serialize();
            }
        }

        // Reservas Pendientes o Confirmadas del modelo: las que impiden reducir stock o dar de baja (CR3/CR4)
        public bool TieneReservasActivas(int idModeloVehiculo)
        {
            lock (_padlock)
            {
                return TieneReservasActivasSinLock(idModeloVehiculo);
            }
        }

        // Asume que quien la llama ya tiene el lock tomado
        private bool TieneReservasActivasSinLock(int idModeloVehiculo)
        {
            return _reservas.Any(r => r.IdModeloVehiculo == idModeloVehiculo &&
                (r.Estado == EstadoReserva.Pendiente || r.Estado == EstadoReserva.Confirmada));
        }

// Comprueba las reglas antes de guardar una imagen. Devuelve null si se puede
// modificar, o el motivo del rechazo. No devuelve el modelo compartido.
        public string? ObtenerErrorModificacionModeloVehiculo(
            int idModeloVehiculo,
            string descripcion,
            decimal precio,
            int nuevoStock,
            string usuarioSolicitante)
        {
            lock (_padlock)
            {
                ModeloVehiculo? modelo = _modelosVehiculo
                    .FirstOrDefault(m => m.Id == idModeloVehiculo);

                if (modelo == null)
                {
                    return "El modelo de vehículo no existe.";
                }

                return ObtenerErrorModificacionSinLock(
                    modelo, descripcion, precio, nuevoStock, usuarioSolicitante);
            }
        }

// Se llama únicamente mientras ya está tomado _padlock.
        private string? ObtenerErrorModificacionSinLock(
            ModeloVehiculo modelo,
            string descripcion,
            decimal precio,
            int nuevoStock,
            string usuarioSolicitante)
        {
            if (!EsCreador(modelo, usuarioSolicitante))
            {
                return "Solo el creador puede modificar este modelo.";
            }

            if (modelo.UnidadesDisponibles <= 0)
            {
                return "No quedan unidades disponibles para modificar el modelo.";
            }

            if (string.IsNullOrWhiteSpace(descripcion) ||
                descripcion.Contains('|') ||
                descripcion.Contains('\n') ||
                descripcion.Contains('\r') ||
                precio <= 0 ||
                nuevoStock < 0)
            {
                return "Los datos nuevos del modelo no son válidos.";
            }

            // Solo las confirmadas descuentan unidades del stock.
            int confirmadas = _reservas.Count(r =>
                r.IdModeloVehiculo == modelo.Id &&
                r.Estado == EstadoReserva.Confirmada);

            // Si cambia el stock, la letra pide que sea MAYOR que las reservas.
            // Si no cambia, permite modificar únicamente otros datos.
            if (nuevoStock != modelo.StockInicial &&
                nuevoStock <= confirmadas)
            {
                return
                    $"El nuevo stock debe ser mayor que las reservas confirmadas ({confirmadas}).";
            }

            return null;
        }

// Vuelve a validar bajo el mismo lock que protege la modificación:
// el estado pudo cambiar mientras Program guardaba la imagen.
        public bool ModificarModeloVehiculo(
            int idModeloVehiculo,
            string descripcion,
            decimal precio,
            DateTime fechaEntregaPrometida,
            int nuevoStock,
            string nombreImagenNueva,
            string usuarioSolicitante,
            out string mensajeError,
            out string? nombreImagenAnterior)
        {
            lock (_padlock)
            {
                mensajeError = string.Empty;
                nombreImagenAnterior = null;

                ModeloVehiculo? modelo = _modelosVehiculo
                    .FirstOrDefault(m => m.Id == idModeloVehiculo);

                if (modelo == null)
                {
                    mensajeError = "El modelo de vehículo no existe.";
                    return false;
                }

                string? error = ObtenerErrorModificacionSinLock(
                    modelo, descripcion, precio, nuevoStock, usuarioSolicitante);

                if (error != null)
                {
                    mensajeError = error;
                    return false;
                }

                int confirmadas = _reservas.Count(r =>
                    r.IdModeloVehiculo == idModeloVehiculo &&
                    r.Estado == EstadoReserva.Confirmada);

                modelo.Descripcion = descripcion;
                modelo.Precio = precio;
                modelo.FechaEntregaPrometida = fechaEntregaPrometida;
                modelo.StockInicial = nuevoStock;
                modelo.UnidadesDisponibles = nuevoStock - confirmadas;
                modelo.UnidadesReservadas = confirmadas;

                if (!string.IsNullOrWhiteSpace(nombreImagenNueva))
                {
                    nombreImagenAnterior = modelo.NombreImagen;
                    modelo.NombreImagen = nombreImagenNueva;
                }

                RegistrarActividad(
                    usuarioSolicitante,
                    TipoActividad.VehiculoModificado,
                    $"Modificación del modelo {modelo.NombreModelo}");

                return true;
            }
        }

        // null: modelo inexistente -  vacío: modelo sin imagen.
        public string? ObtenerNombreImagenDeModelo(int idModelo)
        {
            lock (_padlock)
            {
                ModeloVehiculo? modelo = _modelosVehiculo
                    .FirstOrDefault(m => m.Id == idModelo);

                return modelo?.NombreImagen;
            }
        }
        
        // Da de baja un modelo (CR4). Rechaza la baja si no existe, si el solicitante no está autorizado,
        // o si tiene reservas Pendientes/Confirmadas asociadas. Devuelve el nombre de imagen a borrar
        // físicamente del disco para que lo maneje la capa de Program.cs (SR3).
        public bool EliminarModeloVehiculo(
            int idModeloVehiculo,
            string usuarioSolicitante,
            out string mensajeError,
            out string? nombreImagenBorrar)
        {
            lock (_padlock)
            {
                mensajeError = string.Empty;
                nombreImagenBorrar = null;

                ModeloVehiculo? modelo = _modelosVehiculo.FirstOrDefault(m => m.Id == idModeloVehiculo);

                if (modelo == null)
                {
                    mensajeError = "El modelo de vehículo no existe.";
                    return false;
                }

                if (!EsCreador(modelo, usuarioSolicitante))
                {
                    mensajeError = "Solo el usuario que creó el modelo puede eliminarlo.";
                    return false;
                }

                if (TieneReservasActivasSinLock(idModeloVehiculo))
                {
                    mensajeError = "No se puede eliminar el modelo: existen reservas activas asociadas.";
                    return false;
                }

                nombreImagenBorrar = modelo.NombreImagen;
                _modelosVehiculo.Remove(modelo);

                RegistrarActividad(usuarioSolicitante, TipoActividad.VehiculoEliminado,
                    $"Baja del modelo {modelo.NombreModelo}");

                return true;
            }
        }

        // Asume que quien la llama ya tiene el lock tomado (lee CreadoPorUsuario de un modelo de la lista)
        private static bool EsCreador(ModeloVehiculo modelo, string usuarioSolicitante)
        {
            return modelo.CreadoPorUsuario == usuarioSolicitante;
        }

        // Asume que quien la llama ya tiene el lock tomado
        private void RegistrarActividad(string nombreUsuario, TipoActividad tipo, string detalle)
        {
            int idHistorial = _proximoIdActividad++;
            _historialActividades.Add(new ActividadHistorial(idHistorial, nombreUsuario, tipo, detalle, DateTime.Now));
        }
    }
}
