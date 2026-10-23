using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Edison.Network;
using Edison.Network.Entities;

namespace Edison.Server
{
    // Singleton thread-safe que mantiene el estado del servidor en memoria.
    // El semáforo protege todas las listas y sus contadores. Los objetos compartidos no salen
    // de DbContext: se devuelve texto o una copia construida antes de liberar el semáforo.
    public sealed class DbContext
    {
        private static readonly DbContext _instance = new DbContext();
        private readonly SemaphoreSlim _semaforo = new SemaphoreSlim(1, 1);

        private readonly List<Usuario> _usuarios = new List<Usuario>();
        private readonly List<ModeloVehiculo> _modelosVehiculo = new List<ModeloVehiculo>();
        private readonly List<Reserva> _reservas = new List<Reserva>();
        private readonly List<ActividadHistorial> _historialActividades = new List<ActividadHistorial>();

        // Contadores que solo crecen: a diferencia de Max(id) + 1, no reusan un id ya entregado
        // cuando se borra el elemento que tenía el id más alto. Se leen e incrementan siempre
        // dentro del semáforo.
        private int _proximoIdModelo = 1;
        private int _proximoIdReserva = 1;
        private int _proximoIdActividad = 1;

        private DbContext()
        {
        }

        public static DbContext Instance => _instance;

        // Devuelve true si NombreUsuario/Contrasena coinciden. Devuelve bool y no el Usuario guardado
        // para no sacar referencias de la lista compartida fuera del semáforo (mismo criterio que
        // ObtenerListadoVehiculos). Deja registro en el historial cuando el login es exitoso.
        public async Task<bool> ValidarLoginAsync(string nombreUsuario, string contrasena)
        {
            await _semaforo.WaitAsync();
            try
            {
                bool valido = _usuarios.Any(u =>
                    u.NombreUsuario == nombreUsuario && u.Contrasena == contrasena);

                if (valido)
                {
                    RegistrarActividad(nombreUsuario, TipoActividad.InicioSesion, "Inicio de sesión");
                }

                return valido;
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // Devuelve false si el nombre de usuario ya existe (la comparación distingue mayúsculas).
        // El Usuario se crea acá adentro: nadie de afuera tiene una referencia al objeto guardado.
        public async Task<bool> RegistrarUsuarioAsync(string nombreUsuario, string contrasena)
        {
            await _semaforo.WaitAsync();
            try
            {
                if (_usuarios.Any(u => u.NombreUsuario == nombreUsuario))
                {
                    return false;
                }

                _usuarios.Add(new Usuario(nombreUsuario, contrasena));
                return true;
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // Asigna Id, creador y unidades iniciales, agrega el modelo y deja registro en el historial.
        // El creador sale de la sesión del servidor: lo que haya mandado el cliente en
        // CreadoPorUsuario se pisa, porque si no cualquiera podría crear modelos a nombre de otro.
        public async Task<ModeloVehiculo?> AgregarModeloVehiculoAsync(
            ModeloVehiculo modelo,
            string creadoPorUsuario)
        {
            await _semaforo.WaitAsync();
            try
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

                ModeloVehiculo guardado = CopiarModelo(modelo);
                guardado.Id = _proximoIdModelo++;
                guardado.CreadoPorUsuario = creadoPorUsuario;
                guardado.UnidadesDisponibles = guardado.StockInicial;
                guardado.UnidadesReservadas = 0;

                _modelosVehiculo.Add(guardado);

                RegistrarActividad(
                    guardado.CreadoPorUsuario,
                    TipoActividad.VehiculoCreado,
                    $"Alta de modelo {guardado.NombreModelo}");

                return CopiarModelo(guardado);
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // Arma el listado (un ModeloVehiculo.Serialize() por línea, igual formato que antes) dentro
        // del semáforo. Antes se devolvían los mismos objetos ModeloVehiculo que muta el resto de los
        // métodos y se serializaban afuera, así que un hilo podía leer un modelo a medio
        // modificar (por ejemplo, mientras se confirma una reserva).
        public async Task<string> ObtenerListadoVehiculosAsync()
        {
            await _semaforo.WaitAsync();
            try
            {
                return string.Join("\n", _modelosVehiculo.Select(m => m.Serialize()));
            }
            finally
            {
                _semaforo.Release();
            }
        }
        // Devuelve solamente las actividades del usuario autenticado.
        // Se serializa dentro del semáforo porque la lista es compartida.
        public async Task<string> ObtenerHistorialDeUsuarioAsync(string nombreUsuario)
        {
            await _semaforo.WaitAsync();
            try
            {
                return string.Join(ProtocolConstants.LINE_SEPARATOR,
                    _historialActividades
                        .Where(a => a.NombreUsuario == nombreUsuario)
                        .OrderByDescending(a => a.Id)
                        .Select(a => a.Serialize()));
            }
            finally
            {
                _semaforo.Release();
            }
        }
        
        // Reservas del usuario (CR9), de la más vieja a la más nueva, una Reserva.Serialize() por
        // línea. Se serializa dentro del semáforo por el mismo motivo que ObtenerListadoVehiculos: el
        // hilo de fondo cambia Estado y UltimaActualizacion de estas mismas reservas al procesarlas.
        public async Task<string> ObtenerReservasDeUsuarioAsync(string nombreUsuario)
        {
            await _semaforo.WaitAsync();
            try
            {
                return string.Join(ProtocolConstants.LINE_SEPARATOR, _reservas
                    .Where(r => r.NombreUsuario == nombreUsuario)
                    .OrderBy(r => r.FechaSolicitud)
                    .Select(r => r.Serialize()));
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // Crea una reserva Pendiente sin descontar stock. La disponibilidad al solicitarla solo
        // determina si se admite el pedido; otra reserva pendiente puede competir por la misma unidad.
        // Devuelve una copia porque la reserva guardada podrá cambiar al confirmarse o cancelarse.
        public async Task<Resultado<Reserva>> ReservarAsync(string nombreUsuario, int idModeloVehiculo)
        {
            await _semaforo.WaitAsync();
            try
            {
                ModeloVehiculo? modelo = _modelosVehiculo.FirstOrDefault(m => m.Id == idModeloVehiculo);

                if (modelo == null)
                {
                    return Resultado<Reserva>.Fallo("El modelo no existe.");
                }

                if (modelo.UnidadesDisponibles <= 0)
                {
                    return Resultado<Reserva>.Fallo("No hay unidades disponibles para reservar.");
                }

                DateTime ahora = DateTime.Now;
                int idReserva = _proximoIdReserva++;
                Reserva reserva = new Reserva(
                    idReserva, nombreUsuario, idModeloVehiculo, modelo.NombreModelo, ahora, ahora, EstadoReserva.Pendiente);

                _reservas.Add(reserva);

                RegistrarActividad(nombreUsuario, TipoActividad.ReservaHecha,
                    $"Reserva del modelo {modelo.NombreModelo}");

                return Resultado<Reserva>.Exito(CopiarReserva(reserva));
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // Resuelve una reserva concreta si sigue Pendiente. Ok indica que se resolvió;
        // el estado de la copia devuelta indica si quedó Confirmada o Rechazada.
        public async Task<Resultado<Reserva>> ResolverReservaAsync(int idReserva)
        {
            await _semaforo.WaitAsync();
            try
            {
                Reserva? reserva = _reservas.FirstOrDefault(r => r.Id == idReserva);
                if (reserva == null || reserva.Estado != EstadoReserva.Pendiente)
                {
                    return Resultado<Reserva>.Fallo("La reserva no existe o ya no está pendiente.");
                }

                ResolverReservaSinSemaforo(reserva);
                return Resultado<Reserva>.Exito(CopiarReserva(reserva));
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // Revisa periódicamente las reservas vencidas, de la más antigua a la más nueva.
        public async Task ProcesarReservasPendientesAsync(TimeSpan tiempoResolucion)
        {
            await _semaforo.WaitAsync();
            try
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

                    ResolverReservaSinSemaforo(reserva);
                }
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // Quien llama a este método ya tiene tomado el semáforo.
        private void ResolverReservaSinSemaforo(Reserva reserva)
        {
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

        // Cancela una reserva del usuario (CR6). Se puede cancelar si está Pendiente o Confirmada:
        // - Pendiente → Cancelada: el stock no se toca porque todavía no se había descontado.
        // - Confirmada → Cancelada: la unidad vuelve al modelo y queda disponible para otra reserva
        //   (si el modelo ya no existiera, se cancela igual sin tocar stock).
        // Un id inexistente y una reserva de otro usuario dan el mismo mensaje, para no revelar que
        // existen reservas ajenas. Devuelve una copia de la reserva.
        //
        // Este método y el procesamiento de pendientes toman el mismo semáforo. Si se cancela
        // primero, el timer ya no la procesa. Si el timer confirma primero, la cancelación devuelve
        // la unidad. Nunca se ve un estado intermedio.
        public async Task<Resultado<Reserva>> CancelarReservaAsync(string nombreUsuario, int idReserva)
        {
            await _semaforo.WaitAsync();
            try
            {
                Reserva? reserva = _reservas.FirstOrDefault(r =>
                    r.Id == idReserva && r.NombreUsuario == nombreUsuario);

                if (reserva == null)
                {
                    return Resultado<Reserva>.Fallo("No existe una reserva con ese id para tu usuario.");
                }

                if (reserva.Estado == EstadoReserva.Rechazada)
                {
                    return Resultado<Reserva>.Fallo("No se puede cancelar una reserva rechazada.");
                }

                if (reserva.Estado == EstadoReserva.Cancelada)
                {
                    return Resultado<Reserva>.Fallo("La reserva ya estaba cancelada.");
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

                return Resultado<Reserva>.Exito(CopiarReserva(reserva));
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // Reservas Pendientes o Confirmadas del modelo: las que impiden reducir stock o dar de baja (CR3/CR4)
        public async Task<bool> TieneReservasActivasAsync(int idModeloVehiculo)
        {
            await _semaforo.WaitAsync();
            try
            {
                return TieneReservasActivasSinSemaforo(idModeloVehiculo);
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // Asume que quien la llama ya tiene el semáforo tomado.
        private bool TieneReservasActivasSinSemaforo(int idModeloVehiculo)
        {
            return _reservas.Any(r => r.IdModeloVehiculo == idModeloVehiculo &&
                (r.Estado == EstadoReserva.Pendiente || r.Estado == EstadoReserva.Confirmada));
        }

        // Comprueba las reglas antes de guardar una imagen. Devuelve null si se puede
        // modificar, o el motivo del rechazo. No devuelve el modelo compartido.
        public async Task<string?> ObtenerErrorModificacionModeloVehiculoAsync(
            int idModeloVehiculo,
            string descripcion,
            decimal precio,
            int nuevoStock,
            string usuarioSolicitante)
        {
            await _semaforo.WaitAsync();
            try
            {
                ModeloVehiculo? modelo = _modelosVehiculo
                    .FirstOrDefault(m => m.Id == idModeloVehiculo);

                if (modelo == null)
                {
                    return "El modelo de vehículo no existe.";
                }

                return ObtenerErrorModificacionSinSemaforo(
                    modelo, descripcion, precio, nuevoStock, usuarioSolicitante);
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // Se llama únicamente mientras ya está tomado el semáforo.
        private string? ObtenerErrorModificacionSinSemaforo(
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

        // Vuelve a validar bajo el mismo semáforo que protege la modificación:
        // el estado pudo cambiar mientras Program guardaba la imagen.
        public async Task<Resultado<string?>> ModificarModeloVehiculoAsync(
            int idModeloVehiculo,
            string descripcion,
            decimal precio,
            DateTime fechaEntregaPrometida,
            int nuevoStock,
            string nombreImagenNueva,
            string usuarioSolicitante)
        {
            await _semaforo.WaitAsync();
            try
            {
                ModeloVehiculo? modelo = _modelosVehiculo
                    .FirstOrDefault(m => m.Id == idModeloVehiculo);

                if (modelo == null)
                {
                    return Resultado<string?>.Fallo("El modelo de vehículo no existe.");
                }

                string? error = ObtenerErrorModificacionSinSemaforo(
                    modelo, descripcion, precio, nuevoStock, usuarioSolicitante);

                if (error != null)
                {
                    return Resultado<string?>.Fallo(error);
                }

                string? nombreImagenAnterior = null;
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

                return Resultado<string?>.Exito(nombreImagenAnterior);
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // null: modelo inexistente -  vacío: modelo sin imagen.
        public async Task<string?> ObtenerNombreImagenDeModeloAsync(int idModelo)
        {
            await _semaforo.WaitAsync();
            try
            {
                ModeloVehiculo? modelo = _modelosVehiculo
                    .FirstOrDefault(m => m.Id == idModelo);

                return modelo?.NombreImagen;
            }
            finally
            {
                _semaforo.Release();
            }
        }
        
        // Da de baja un modelo (CR4). Rechaza la baja si no existe, si el solicitante no está autorizado,
        // o si tiene reservas Pendientes/Confirmadas asociadas. Devuelve el nombre de imagen a borrar
        // físicamente del disco para que lo maneje la capa de Program.cs (SR3).
        public async Task<Resultado<string?>> EliminarModeloVehiculoAsync(
            int idModeloVehiculo,
            string usuarioSolicitante)
        {
            await _semaforo.WaitAsync();
            try
            {
                ModeloVehiculo? modelo = _modelosVehiculo.FirstOrDefault(m => m.Id == idModeloVehiculo);

                if (modelo == null)
                {
                    return Resultado<string?>.Fallo("El modelo de vehículo no existe.");
                }

                if (!EsCreador(modelo, usuarioSolicitante))
                {
                    return Resultado<string?>.Fallo("Solo el usuario que creó el modelo puede eliminarlo.");
                }

                if (TieneReservasActivasSinSemaforo(idModeloVehiculo))
                {
                    return Resultado<string?>.Fallo("No se puede eliminar el modelo: existen reservas activas asociadas.");
                }

                string nombreImagenBorrar = modelo.NombreImagen;
                _modelosVehiculo.Remove(modelo);

                RegistrarActividad(usuarioSolicitante, TipoActividad.VehiculoEliminado,
                    $"Baja del modelo {modelo.NombreModelo}");

                return Resultado<string?>.Exito(nombreImagenBorrar);
            }
            finally
            {
                _semaforo.Release();
            }
        }

        // Asume que quien la llama ya tiene el semáforo tomado (lee el creador de la lista).
        private static bool EsCreador(ModeloVehiculo modelo, string usuarioSolicitante)
        {
            return modelo.CreadoPorUsuario == usuarioSolicitante;
        }

        // Asume que quien la llama ya tiene el semáforo tomado.
        private void RegistrarActividad(string nombreUsuario, TipoActividad tipo, string detalle)
        {
            int idHistorial = _proximoIdActividad++;
            _historialActividades.Add(new ActividadHistorial(idHistorial, nombreUsuario, tipo, detalle, DateTime.Now));
        }

        private static ModeloVehiculo CopiarModelo(ModeloVehiculo modelo)
        {
            return new ModeloVehiculo(
                modelo.Id,
                modelo.NombreModelo,
                modelo.Descripcion,
                modelo.Precio,
                modelo.FechaEntregaPrometida,
                modelo.StockInicial,
                modelo.UnidadesDisponibles,
                modelo.UnidadesReservadas,
                modelo.NombreImagen,
                modelo.CreadoPorUsuario);
        }

        private static Reserva CopiarReserva(Reserva reserva)
        {
            return new Reserva(
                reserva.Id,
                reserva.NombreUsuario,
                reserva.IdModeloVehiculo,
                reserva.NombreModelo,
                reserva.FechaSolicitud,
                reserva.UltimaActualizacion,
                reserva.Estado);
        }
    }
}
