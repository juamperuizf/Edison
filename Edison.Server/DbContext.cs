using System;
using System.Collections.Generic;
using System.Linq;
using Edison.Network.Entities;

namespace Edison.Server
{
    // Singleton thread-safe que mantiene el estado del servidor en memoria.
    // Toda la mutua exclusión queda encapsulada acá: cada método público hace su propio lock(_padlock),
    // las listas son privadas y nunca salen del objeto sin copiarse.
    public class DbContext
    {
        private static readonly object _padlock = new object();
        private static DbContext? _instance;

        private readonly List<Usuario> _usuarios = new List<Usuario>();
        private readonly List<ModeloVehiculo> _modelosVehiculo = new List<ModeloVehiculo>();
        private readonly List<Reserva> _reservas = new List<Reserva>();
        private readonly List<ActividadHistorial> _historialActividades = new List<ActividadHistorial>();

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

        // Devuelve el usuario si NombreUsuario/Contrasena coinciden; null si no hay match.
        // Deja registro en el historial cuando el login es exitoso.
        public Usuario? ValidarLogin(string nombreUsuario, string contrasena)
        {
            lock (_padlock)
            {
                Usuario? usuario = _usuarios.FirstOrDefault(u =>
                    u.NombreUsuario == nombreUsuario && u.Contrasena == contrasena);

                if (usuario != null)
                {
                    RegistrarActividad(nombreUsuario, TipoActividad.InicioSesion, "Inicio de sesión");
                }

                return usuario;
            }
        }

        // Devuelve false si el nombre de usuario ya existe
        public bool RegistrarUsuario(Usuario usuario)
        {
            lock (_padlock)
            {
                if (_usuarios.Any(u => u.NombreUsuario == usuario.NombreUsuario))
                {
                    return false;
                }

                _usuarios.Add(usuario);
                return true;
            }
        }

        // Asigna Id y unidades iniciales, agrega el modelo y deja registro en el historial
        public ModeloVehiculo AgregarModeloVehiculo(ModeloVehiculo modelo)
        {
            lock (_padlock)
            {
                modelo.Id = ProximoId(_modelosVehiculo, m => m.Id);
                modelo.UnidadesDisponibles = modelo.StockInicial;
                modelo.UnidadesReservadas = 0;

                _modelosVehiculo.Add(modelo);
                RegistrarActividad(modelo.CreadoPorUsuario, TipoActividad.VehiculoCreado,
                    $"Alta de modelo {modelo.NombreModelo}");

                return modelo;
            }
        }

        // Copia de los modelos actuales; nunca se expone la lista interna
        public List<ModeloVehiculo> ObtenerModelosVehiculo()
        {
            lock (_padlock)
            {
                return new List<ModeloVehiculo>(_modelosVehiculo);
            }
        }

        // Crea la reserva en estado Pendiente y descuenta la unidad disponible de forma atómica.
        // Devuelve null si el modelo no existe o no tiene unidades disponibles.
        public Reserva? Reservar(string nombreUsuario, int idModeloVehiculo)
        {
            lock (_padlock)
            {
                ModeloVehiculo? modelo = _modelosVehiculo.FirstOrDefault(m => m.Id == idModeloVehiculo);

                if (modelo == null || modelo.UnidadesDisponibles <= 0)
                {
                    return null;
                }

                DateTime ahora = DateTime.Now;
                int idReserva = ProximoId(_reservas, r => r.Id);
                Reserva reserva = new Reserva(
                    idReserva, nombreUsuario, idModeloVehiculo, modelo.NombreModelo, ahora, ahora, EstadoReserva.Pendiente);

                _reservas.Add(reserva);
                modelo.UnidadesDisponibles--;
                modelo.UnidadesReservadas++;

                RegistrarActividad(nombreUsuario, TipoActividad.ReservaHecha,
                    $"Reserva del modelo {modelo.NombreModelo}");

                return reserva;
            }
        }

        // Llamado periódicamente por el hilo de fondo del servidor (CR5).
        // Confirma o rechaza cada reserva Pendiente según la disponibilidad actual del modelo asociado.
        public void ProcesarReservasPendientes()
        {
            lock (_padlock)
            {
                foreach (Reserva reserva in _reservas)
                {
                    if (reserva.Estado != EstadoReserva.Pendiente)
                    {
                        continue;
                    }

                    ModeloVehiculo? modelo = _modelosVehiculo.FirstOrDefault(m => m.Id == reserva.IdModeloVehiculo);

                    if (modelo != null && modelo.UnidadesDisponibles > 0)
                    {
                        modelo.UnidadesDisponibles--;
                        reserva.Estado = EstadoReserva.Confirmada;
                        reserva.UltimaActualizacion = DateTime.Now;

                        RegistrarActividad(reserva.NombreUsuario, TipoActividad.ReservaConfirmada,
                            $"Reserva #{reserva.Id} del modelo {reserva.NombreModelo} confirmada");
                    }
                    else
                    {
                        reserva.Estado = EstadoReserva.Rechazada;
                        reserva.UltimaActualizacion = DateTime.Now;

                        RegistrarActividad(reserva.NombreUsuario, TipoActividad.ReservaRechazada,
                            $"Reserva #{reserva.Id} del modelo {reserva.NombreModelo} rechazada por falta de stock");
                    }
                }
            }
        }

        // Reservas Pendientes o Confirmadas del modelo: las que impiden reducir stock o dar de baja (CR3/CR4)
        public bool TieneReservasActivas(int idModeloVehiculo)
        {
            lock (_padlock)
            {
                return _reservas.Any(r => r.IdModeloVehiculo == idModeloVehiculo &&
                    (r.Estado == EstadoReserva.Pendiente || r.Estado == EstadoReserva.Confirmada));
            }
        }

        // Modifica los datos de un modelo existente (CR3). Solo el usuario creador o un administrador pueden
        // hacerlo, y el nuevo stock no puede quedar por debajo de las reservas activas vigentes.
        public bool ModificarModeloVehiculo(
            int idModeloVehiculo,
            string descripcion,
            decimal precio,
            DateTime fechaEntregaPrometida,
            int nuevoStock,
            string nombreImagenNueva,
            string usuarioSolicitante,
            out string mensajeError)
        {
            lock (_padlock)
            {
                mensajeError = string.Empty;

                ModeloVehiculo? modelo = _modelosVehiculo.FirstOrDefault(m => m.Id == idModeloVehiculo);

                if (modelo == null)
                {
                    mensajeError = "El modelo de vehículo no existe.";
                    return false;
                }

                if (!EsCreadorOAdministrador(modelo, usuarioSolicitante))
                {
                    mensajeError = "Solo el usuario que creó el modelo o un administrador pueden modificarlo.";
                    return false;
                }

                int reservasActivas = _reservas.Count(r => r.IdModeloVehiculo == idModeloVehiculo &&
                    (r.Estado == EstadoReserva.Pendiente || r.Estado == EstadoReserva.Confirmada));

                if (nuevoStock < reservasActivas)
                {
                    mensajeError =
                        $"El nuevo stock ({nuevoStock}) no puede ser menor a las reservas vigentes ({reservasActivas}).";
                    return false;
                }

                modelo.Descripcion = descripcion;
                modelo.Precio = precio;
                modelo.FechaEntregaPrometida = fechaEntregaPrometida;
                modelo.StockInicial = nuevoStock;
                modelo.UnidadesDisponibles = nuevoStock - reservasActivas;

                if (!string.IsNullOrWhiteSpace(nombreImagenNueva))
                {
                    modelo.NombreImagen = nombreImagenNueva;
                }

                RegistrarActividad(usuarioSolicitante, TipoActividad.VehiculoModificado,
                    $"Modificación del modelo {modelo.NombreModelo}");

                return true;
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

                if (!EsCreadorOAdministrador(modelo, usuarioSolicitante))
                {
                    mensajeError = "Solo el usuario que creó el modelo o un administrador pueden eliminarlo.";
                    return false;
                }

                if (TieneReservasActivas(idModeloVehiculo))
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

        // Asume que quien la llama ya tiene el lock tomado
        private bool EsCreadorOAdministrador(ModeloVehiculo modelo, string usuarioSolicitante)
        {
            if (modelo.CreadoPorUsuario == usuarioSolicitante)
            {
                return true;
            }

            Usuario? usuario = _usuarios.FirstOrDefault(u => u.NombreUsuario == usuarioSolicitante);
            return usuario != null && usuario.EsAdministrador;
        }

        // Asume que quien la llama ya tiene el lock tomado
        private void RegistrarActividad(string nombreUsuario, TipoActividad tipo, string detalle)
        {
            int idHistorial = ProximoId(_historialActividades, h => h.Id);
            _historialActividades.Add(new ActividadHistorial(idHistorial, nombreUsuario, tipo, detalle, DateTime.Now));
        }

        private static int ProximoId<T>(List<T> lista, Func<T, int> idSelector)
        {
            return lista.Count > 0 ? lista.Max(idSelector) + 1 : 1;
        }
    }
}
