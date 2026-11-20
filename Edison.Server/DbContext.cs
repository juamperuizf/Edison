using Edison.Network;
using Edison.Network.Entities;
using MySqlConnector;

namespace Edison.Server;

// Conserva el contrato que consumen los handlers. Cada operación abre su propia conexión
// el pool del driver evita compartir una conexión abierta entre tareas.
public sealed class DbContext
{
    private static readonly DbContext _instance = new DbContext();
    private readonly SemaphoreSlim _semaforo = new SemaphoreSlim(1, 1);

    private DbContext()
    {
    }

    public static DbContext Instance => _instance;

    public static async Task VerificarConexionAsync()
    {
        await using MySqlConnection conexion = await AbrirConexionAsync();
        using MySqlCommand comando = new MySqlCommand("SELECT 1 FROM usuarios LIMIT 1", conexion);
        await comando.ExecuteScalarAsync();
    }

    private static async Task<MySqlConnection> AbrirConexionAsync()
    {
        MySqlConnection conexion = new MySqlConnection(
            SettingsManager.Read(ConfigKeys.DbConnectionString));

        try
        {
            await conexion.OpenAsync();
            return conexion;
        }
        catch
        {
            await conexion.DisposeAsync();
            throw;
        }
    }

    public async Task<bool> ValidarLoginAsync(string nombreUsuario, string contrasena)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            await using MySqlTransaction transaccion = await conexion.BeginTransactionAsync();

            using MySqlCommand comando = new MySqlCommand(
                "SELECT 1 FROM usuarios WHERE nombre_usuario = @usuario AND contrasena = @contrasena",
                conexion, transaccion);
            comando.Parameters.AddWithValue("@usuario", nombreUsuario);
            comando.Parameters.AddWithValue("@contrasena", contrasena);

            bool valido = await comando.ExecuteScalarAsync() != null;
            if (valido)
            {
                await RegistrarActividadAsync(
                    conexion, transaccion, nombreUsuario, TipoActividad.InicioSesion, "Inicio de sesión");
            }

            await transaccion.CommitAsync();
            return valido;
        }
        finally
        {
            _semaforo.Release();
        }
    }

    public async Task<bool> RegistrarUsuarioAsync(string nombreUsuario, string contrasena)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            using MySqlCommand comando = new MySqlCommand(
                "INSERT INTO usuarios (nombre_usuario, contrasena) VALUES (@usuario, @contrasena)",
                conexion);
            comando.Parameters.AddWithValue("@usuario", nombreUsuario);
            comando.Parameters.AddWithValue("@contrasena", contrasena);

            try
            {
                await comando.ExecuteNonQueryAsync();
                return true;
            }
            catch (MySqlException ex) when (ex.Number == 1062)
            {
                return false;
            }
        }
        finally
        {
            _semaforo.Release();
        }
    }

    public async Task<ModeloVehiculo?> AgregarModeloVehiculoAsync(
        ModeloVehiculo modelo, string creadoPorUsuario)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            await using MySqlTransaction transaccion = await conexion.BeginTransactionAsync();

            // La regla original usa OrdinalIgnoreCase, no la colación de MySQL.
            using (MySqlCommand nombres = new MySqlCommand(
                       "SELECT nombre_modelo FROM modelos", conexion, transaccion))
            {
                await using MySqlDataReader lector = await nombres.ExecuteReaderAsync();
                while (await lector.ReadAsync())
                {
                    if (string.Equals(
                            lector.GetString(0), modelo.NombreModelo,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }
                }
            }

            using MySqlCommand insertar = new MySqlCommand(
                """
                INSERT INTO modelos
                    (nombre_modelo, descripcion, precio, fecha_entrega_prometida,
                     stock_inicial, nombre_imagen, creado_por_usuario)
                VALUES
                    (@nombre, @descripcion, @precio, @fecha, @stock, @imagen, @creador)
                """,
                conexion, transaccion);
            insertar.Parameters.AddWithValue("@nombre", modelo.NombreModelo);
            insertar.Parameters.AddWithValue("@descripcion", modelo.Descripcion);
            insertar.Parameters.AddWithValue("@precio", modelo.Precio);
            insertar.Parameters.AddWithValue("@fecha", modelo.FechaEntregaPrometida);
            insertar.Parameters.AddWithValue("@stock", modelo.StockInicial);
            insertar.Parameters.AddWithValue("@imagen", modelo.NombreImagen ?? string.Empty);
            insertar.Parameters.AddWithValue("@creador", creadoPorUsuario);
            await insertar.ExecuteNonQueryAsync();

            int id = checked((int)insertar.LastInsertedId);
            await RegistrarActividadAsync(
                conexion, transaccion, creadoPorUsuario, TipoActividad.VehiculoCreado,
                $"Alta de modelo {modelo.NombreModelo}");
            await transaccion.CommitAsync();

            return new ModeloVehiculo(
                id, modelo.NombreModelo, modelo.Descripcion, modelo.Precio,
                modelo.FechaEntregaPrometida, modelo.StockInicial,
                modelo.StockInicial, 0, modelo.NombreImagen ?? string.Empty, creadoPorUsuario);
        }
        finally
        {
            _semaforo.Release();
        }
    }

    // Formato del protocolo TCP: un modelo serializado por línea.
    public async Task<string> ObtenerListadoVehiculosAsync()
    {
        List<ModeloVehiculo> modelos = await ObtenerModelosAsync();
        return string.Join(ProtocolConstants.LINE_SEPARATOR, modelos.Select(m => m.Serialize()));
    }

    // La misma consulta como objetos, para el servicio gRPC.
    public async Task<List<ModeloVehiculo>> ObtenerModelosAsync()
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            using MySqlCommand comando = new MySqlCommand(
                ConsultaModelos + " ORDER BY m.id", conexion);
            await using MySqlDataReader lector = await comando.ExecuteReaderAsync();

            List<ModeloVehiculo> modelos = new List<ModeloVehiculo>();
            while (await lector.ReadAsync())
            {
                modelos.Add(LeerModelo(lector));
            }

            return modelos;
        }
        finally
        {
            _semaforo.Release();
        }
    }

    public async Task<string> ObtenerHistorialDeUsuarioAsync(string nombreUsuario)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            using MySqlCommand comando = new MySqlCommand(
                """
                SELECT id, nombre_usuario, tipo_actividad, detalle, fecha_hora_utc
                FROM historial_actividades
                WHERE nombre_usuario = @usuario
                ORDER BY id DESC
                """, conexion);
            comando.Parameters.AddWithValue("@usuario", nombreUsuario);
            await using MySqlDataReader lector = await comando.ExecuteReaderAsync();

            List<string> actividades = new List<string>();
            while (await lector.ReadAsync())
            {
                ActividadHistorial actividad = new ActividadHistorial(
                    lector.GetInt32(0),
                    lector.GetString(1),
                    Enum.Parse<TipoActividad>(lector.GetString(2)),
                    lector.GetString(3),
                    DesdeUtc(lector.GetDateTime(4)));
                actividades.Add(actividad.Serialize());
            }

            return string.Join(ProtocolConstants.LINE_SEPARATOR, actividades);
        }
        finally
        {
            _semaforo.Release();
        }
    }

    // Formato del protocolo TCP: una reserva serializada por línea.
    public async Task<string> ObtenerReservasDeUsuarioAsync(string nombreUsuario)
    {
        List<Reserva> reservas = await ObtenerListaReservasDeUsuarioAsync(nombreUsuario);
        return string.Join(ProtocolConstants.LINE_SEPARATOR, reservas.Select(r => r.Serialize()));
    }

    // La misma consulta como objetos, para el servicio gRPC.
    public async Task<List<Reserva>> ObtenerListaReservasDeUsuarioAsync(string nombreUsuario)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            using MySqlCommand comando = new MySqlCommand(
                """
                SELECT id, nombre_usuario, id_modelo_vehiculo, nombre_modelo,
                       fecha_solicitud_utc, ultima_actualizacion_utc, estado, precio, pago_en_curso
                FROM reservas
                WHERE nombre_usuario = @usuario
                ORDER BY fecha_solicitud_utc, id
                """, conexion);
            comando.Parameters.AddWithValue("@usuario", nombreUsuario);
            await using MySqlDataReader lector = await comando.ExecuteReaderAsync();

            List<Reserva> reservas = new List<Reserva>();
            while (await lector.ReadAsync())
            {
                reservas.Add(LeerReserva(lector));
            }

            return reservas;
        }
        finally
        {
            _semaforo.Release();
        }
    }

    // Consulta de una reserva por id, sin filtrar por usuario: la usa el servicio gRPC.
    public async Task<Reserva?> ObtenerReservaPorIdAsync(int idReserva)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            using MySqlCommand comando = new MySqlCommand(
                """
                SELECT id, nombre_usuario, id_modelo_vehiculo, nombre_modelo,
                       fecha_solicitud_utc, ultima_actualizacion_utc, estado, precio, pago_en_curso
                FROM reservas
                WHERE id = @id
                """, conexion);
            comando.Parameters.AddWithValue("@id", idReserva);
            await using MySqlDataReader lector = await comando.ExecuteReaderAsync();
            return await lector.ReadAsync() ? LeerReserva(lector) : null;
        }
        finally
        {
            _semaforo.Release();
        }
    }

    // El servidor de pagos avisa que registró un pago para la reserva. Se valida y se marca en la
    // misma transacción, con la fila bloqueada (FOR UPDATE): dos pedidos de pago simultáneos para la
    // misma reserva no pueden pasar los dos la validación.
    public async Task<Resultado<Reserva>> AsociarPagoAsync(int idReserva, string nombreUsuario)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            await using MySqlTransaction transaccion = await conexion.BeginTransactionAsync();
            Reserva? reserva = await ObtenerReservaAsync(
                conexion, transaccion, idReserva, nombreUsuario);

            if (reserva == null)
            {
                return Resultado<Reserva>.Fallo(
                    "No existe una reserva con ese id para el usuario.");
            }

            if (reserva.Estado == EstadoReserva.Vendida)
            {
                return Resultado<Reserva>.Fallo("La reserva ya tiene un pago acreditado.");
            }

            if (reserva.Estado != EstadoReserva.Confirmada)
            {
                return Resultado<Reserva>.Fallo(
                    $"Solo se pueden pagar reservas confirmadas (estado actual: {reserva.Estado}).");
            }

            if (reserva.PagoEnCurso)
            {
                return Resultado<Reserva>.Fallo("La reserva ya tiene un pago en curso.");
            }

            await MarcarPagoEnCursoAsync(conexion, transaccion, idReserva, true);
            await transaccion.CommitAsync();

            reserva.PagoEnCurso = true;
            return Resultado<Reserva>.Exito(reserva);
        }
        finally
        {
            _semaforo.Release();
        }
    }

    // El pago fue rechazado: la reserva vuelve a poder pagarse o cancelarse. Si ya no está
    // Confirmada (por ejemplo, quedó Vendida) no hay nada que liberar.
    public async Task<Resultado<Reserva>> LiberarPagoAsync(int idReserva)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            await using MySqlTransaction transaccion = await conexion.BeginTransactionAsync();
            Reserva? reserva = await ObtenerReservaAsync(conexion, transaccion, idReserva);

            if (reserva == null)
            {
                return Resultado<Reserva>.Fallo("La reserva no existe.");
            }

            if (reserva.Estado == EstadoReserva.Confirmada && reserva.PagoEnCurso)
            {
                await MarcarPagoEnCursoAsync(conexion, transaccion, idReserva, false);
                reserva.PagoEnCurso = false;
            }

            await transaccion.CommitAsync();
            return Resultado<Reserva>.Exito(reserva);
        }
        finally
        {
            _semaforo.Release();
        }
    }

    public async Task<Resultado<Reserva>> ReservarAsync(string nombreUsuario, int idModeloVehiculo)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            await using MySqlTransaction transaccion = await conexion.BeginTransactionAsync();
            ModeloVehiculo? modelo = await ObtenerModeloAsync(
                conexion, transaccion, idModeloVehiculo, bloquear: true);

            if (modelo == null)
            {
                return Resultado<Reserva>.Fallo("El modelo no existe.");
            }

            if (modelo.UnidadesDisponibles <= 0)
            {
                return Resultado<Reserva>.Fallo("No hay unidades disponibles para reservar.");
            }

            DateTime ahoraUtc = DateTime.UtcNow;
            using MySqlCommand insertar = new MySqlCommand(
                """
                INSERT INTO reservas
                    (nombre_usuario, id_modelo_vehiculo, nombre_modelo,
                     fecha_solicitud_utc, ultima_actualizacion_utc, estado, precio, pago_en_curso)
                VALUES
                    (@usuario, @modelo, @nombre, @fecha, @fecha, @estado, @precio, FALSE)
                """, conexion, transaccion);
            insertar.Parameters.AddWithValue("@usuario", nombreUsuario);
            insertar.Parameters.AddWithValue("@modelo", idModeloVehiculo);
            insertar.Parameters.AddWithValue("@nombre", modelo.NombreModelo);
            insertar.Parameters.AddWithValue("@fecha", ahoraUtc);
            insertar.Parameters.AddWithValue("@estado", EstadoReserva.Pendiente.ToString());
            // SP1: el precio se copia del modelo en este momento. El modelo está bloqueado por la
            // transacción (FOR UPDATE), así que no puede cambiar entre la lectura y este INSERT.
            insertar.Parameters.AddWithValue("@precio", modelo.Precio);
            await insertar.ExecuteNonQueryAsync();

            int id = checked((int)insertar.LastInsertedId);
            await RegistrarActividadAsync(
                conexion, transaccion, nombreUsuario, TipoActividad.ReservaHecha,
                $"Reserva del modelo {modelo.NombreModelo}");
            await transaccion.CommitAsync();

            DateTime fechaLocal = ahoraUtc.ToLocalTime();
            Reserva reserva = new Reserva(
                id, nombreUsuario, idModeloVehiculo, modelo.NombreModelo,
                fechaLocal, fechaLocal, EstadoReserva.Pendiente, modelo.Precio, false);
            return Resultado<Reserva>.Exito(reserva);
        }
        finally
        {
            _semaforo.Release();
        }
    }

    public async Task<Resultado<Reserva>> ResolverReservaAsync(int idReserva)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            await using MySqlTransaction transaccion = await conexion.BeginTransactionAsync();
            Reserva? reserva = await ObtenerReservaAsync(conexion, transaccion, idReserva);

            if (reserva == null || reserva.Estado != EstadoReserva.Pendiente)
            {
                return Resultado<Reserva>.Fallo("La reserva no existe o ya no está pendiente.");
            }

            ModeloVehiculo? modelo = await ObtenerModeloAsync(
                conexion, transaccion, reserva.IdModeloVehiculo, bloquear: true);
            bool confirmar = modelo != null && modelo.UnidadesDisponibles > 0;
            EstadoReserva estado = confirmar ? EstadoReserva.Confirmada : EstadoReserva.Rechazada;

            DateTime ahoraUtc = DateTime.UtcNow;
            await ActualizarReservaAsync(conexion, transaccion, idReserva, estado, ahoraUtc);

            if (confirmar)
            {
                await RegistrarActividadAsync(
                    conexion, transaccion, reserva.NombreUsuario, TipoActividad.ReservaConfirmada,
                    $"Reserva #{reserva.Id} del modelo {reserva.NombreModelo} confirmada");
            }
            else
            {
                string motivo = modelo == null
                    ? "el modelo ya no existe"
                    : "sin unidades disponibles";
                await RegistrarActividadAsync(
                    conexion, transaccion, reserva.NombreUsuario, TipoActividad.ReservaRechazada,
                    $"Reserva #{reserva.Id} rechazada: {motivo}");
            }

            await transaccion.CommitAsync();
            reserva.Estado = estado;
            reserva.UltimaActualizacion = ahoraUtc.ToLocalTime();
            return Resultado<Reserva>.Exito(reserva);
        }
        finally
        {
            _semaforo.Release();
        }
    }

    // Al reiniciar el servidor, las pendientes siguen en MySQL y se reprograman
    // por el tiempo que les reste desde la solicitud original.
    public async Task<List<Reserva>> ObtenerReservasPendientesAsync()
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            using MySqlCommand comando = new MySqlCommand(
                """
                SELECT id, nombre_usuario, id_modelo_vehiculo, nombre_modelo,
                       fecha_solicitud_utc, ultima_actualizacion_utc, estado, precio, pago_en_curso
                FROM reservas
                WHERE estado = @pendiente
                ORDER BY fecha_solicitud_utc, id
                """, conexion);
            comando.Parameters.AddWithValue("@pendiente", EstadoReserva.Pendiente.ToString());
            await using MySqlDataReader lector = await comando.ExecuteReaderAsync();

            List<Reserva> pendientes = new List<Reserva>();
            while (await lector.ReadAsync())
            {
                pendientes.Add(LeerReserva(lector));
            }

            return pendientes;
        }
        finally
        {
            _semaforo.Release();
        }
    }

    // Una confirmación ya persistida puede no tener archivo si falló el disco justo
    // después del commit. Al iniciar se vuelven a generar sus comprobantes.
    public async Task<List<Reserva>> ObtenerReservasConfirmadasAsync()
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            using MySqlCommand comando = new MySqlCommand(
                """
                SELECT id, nombre_usuario, id_modelo_vehiculo, nombre_modelo,
                       fecha_solicitud_utc, ultima_actualizacion_utc, estado, precio, pago_en_curso
                FROM reservas
                WHERE estado = @confirmada
                ORDER BY id
                """, conexion);
            comando.Parameters.AddWithValue("@confirmada", EstadoReserva.Confirmada.ToString());
            await using MySqlDataReader lector = await comando.ExecuteReaderAsync();

            List<Reserva> confirmadas = new List<Reserva>();
            while (await lector.ReadAsync())
                confirmadas.Add(LeerReserva(lector));
            return confirmadas;
        }
        finally
        {
            _semaforo.Release();
        }
    }

    public async Task<Resultado<Reserva>> CancelarReservaAsync(string nombreUsuario, int idReserva)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            await using MySqlTransaction transaccion = await conexion.BeginTransactionAsync();
            Reserva? reserva = await ObtenerReservaAsync(
                conexion, transaccion, idReserva, nombreUsuario);

            if (reserva == null)
            {
                return Resultado<Reserva>.Fallo(
                    "No existe una reserva con ese id para tu usuario.");
            }

            if (reserva.Estado == EstadoReserva.Rechazada)
            {
                return Resultado<Reserva>.Fallo("No se puede cancelar una reserva rechazada.");
            }

            if (reserva.Estado == EstadoReserva.Cancelada)
            {
                return Resultado<Reserva>.Fallo("La reserva ya estaba cancelada.");
            }

            // SP1: una reserva con pago asociado no se cancela. Vendida es un pago ya acreditado;
            // PagoEnCurso es un pago registrado que todavía no fue rechazado.
            if (reserva.Estado == EstadoReserva.Vendida)
            {
                return Resultado<Reserva>.Fallo(
                    "No se puede cancelar una reserva que ya fue pagada.");
            }

            if (reserva.PagoEnCurso)
            {
                return Resultado<Reserva>.Fallo(
                    "No se puede cancelar una reserva con un pago en curso.");
            }

            // Si estaba Confirmada, dejar de contarla devuelve la unidad disponible.
            // El modelo se bloquea para coordinar con una resolución en otro proceso.
            if (reserva.Estado == EstadoReserva.Confirmada)
            {
                await ObtenerModeloAsync(
                    conexion, transaccion, reserva.IdModeloVehiculo, bloquear: true);
            }

            DateTime ahoraUtc = DateTime.UtcNow;
            await ActualizarReservaAsync(
                conexion, transaccion, idReserva, EstadoReserva.Cancelada, ahoraUtc);
            await RegistrarActividadAsync(
                conexion, transaccion, nombreUsuario, TipoActividad.ReservaCancelada,
                $"Reserva #{reserva.Id} del modelo {reserva.NombreModelo} cancelada");
            await transaccion.CommitAsync();

            reserva.Estado = EstadoReserva.Cancelada;
            reserva.UltimaActualizacion = ahoraUtc.ToLocalTime();
            return Resultado<Reserva>.Exito(reserva);
        }
        finally
        {
            _semaforo.Release();
        }
    }

    // SP3: registra la venta de una reserva a partir de la notificación de un pago acreditado.
    //
    // Es idempotente: si la notificación de ese pago ya se había procesado, devuelve la venta que
    // se creó la primera vez y no toca nada. Eso se controla en tres niveles:
    //   1) se busca primero una venta con ese id de pago;
    //   2) todo corre en una transacción con la reserva bloqueada (FOR UPDATE), así dos
    //      notificaciones simultáneas no pueden pasar las dos la validación;
    //   3) la tabla ventas tiene claves únicas por pago y por reserva.
    public async Task<ResultadoVenta> RegistrarVentaAsync(
        int idPago, int idReserva, decimal importe, DateTime fechaPagoUtc)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            await using MySqlTransaction transaccion = await conexion.BeginTransactionAsync();

            // Primero la reserva, para bloquear su fila antes de mirar si ya hay una venta.
            Reserva? reserva = await ObtenerReservaAsync(conexion, transaccion, idReserva);

            Venta? existente = await ObtenerVentaPorPagoAsync(conexion, transaccion, idPago);
            if (existente != null)
            {
                return existente.IdReserva == idReserva
                    ? ResultadoVenta.YaRegistrada(existente)
                    : ResultadoVenta.Rechazada("Ese pago ya está registrado para otra reserva.");
            }

            if (reserva == null)
            {
                return ResultadoVenta.ReservaInexistente();
            }

            if (reserva.Estado == EstadoReserva.Vendida)
            {
                return ResultadoVenta.Rechazada("La reserva ya fue vendida con otro pago.");
            }

            if (reserva.Estado != EstadoReserva.Confirmada)
            {
                return ResultadoVenta.Rechazada(
                    $"Solo se puede vender una reserva confirmada (estado actual: {reserva.Estado}).");
            }

            // No hay pagos parciales: el importe tiene que ser el precio congelado en la reserva.
            if (importe != reserva.Precio)
            {
                return ResultadoVenta.Rechazada(
                    "El importe del pago no coincide con el precio de la reserva.");
            }

            DateTime ahoraUtc = DateTime.UtcNow;
            using MySqlCommand insertar = new MySqlCommand(
                """
                INSERT INTO ventas
                    (id_reserva, id_pago, nombre_usuario, id_modelo_vehiculo, nombre_modelo,
                     importe, fecha_pago_utc, fecha_registro_utc)
                VALUES
                    (@reserva, @pago, @usuario, @modelo, @nombre, @importe, @fechaPago, @fechaRegistro)
                """, conexion, transaccion);
            insertar.Parameters.AddWithValue("@reserva", reserva.Id);
            insertar.Parameters.AddWithValue("@pago", idPago);
            insertar.Parameters.AddWithValue("@usuario", reserva.NombreUsuario);
            insertar.Parameters.AddWithValue("@modelo", reserva.IdModeloVehiculo);
            insertar.Parameters.AddWithValue("@nombre", reserva.NombreModelo);
            insertar.Parameters.AddWithValue("@importe", importe);
            insertar.Parameters.AddWithValue("@fechaPago", fechaPagoUtc);
            insertar.Parameters.AddWithValue("@fechaRegistro", ahoraUtc);
            await insertar.ExecuteNonQueryAsync();
            int idVenta = checked((int)insertar.LastInsertedId);

            // La reserva pasa a Vendida y deja de tener un pago "en curso": ya está acreditado.
            await ActualizarReservaAsync(
                conexion, transaccion, reserva.Id, EstadoReserva.Vendida, ahoraUtc);
            await MarcarPagoEnCursoAsync(conexion, transaccion, reserva.Id, false);

            await RegistrarActividadAsync(
                conexion, transaccion, reserva.NombreUsuario, TipoActividad.CompraRealizada,
                $"Compra del modelo {reserva.NombreModelo} (reserva #{reserva.Id})");
            await transaccion.CommitAsync();

            return ResultadoVenta.Creada(new Venta
            {
                Id = idVenta,
                IdReserva = reserva.Id,
                IdPago = idPago,
                NombreUsuario = reserva.NombreUsuario,
                IdModeloVehiculo = reserva.IdModeloVehiculo,
                NombreModelo = reserva.NombreModelo,
                Importe = importe,
                FechaPagoUtc = fechaPagoUtc,
                FechaRegistroUtc = ahoraUtc
            });
        }
        finally
        {
            _semaforo.Release();
        }
    }

    private static async Task<Venta?> ObtenerVentaPorPagoAsync(
        MySqlConnection conexion, MySqlTransaction transaccion, int idPago)
    {
        using MySqlCommand comando = new MySqlCommand(
            """
            SELECT id, id_reserva, id_pago, nombre_usuario, id_modelo_vehiculo, nombre_modelo,
                   importe, fecha_pago_utc, fecha_registro_utc
            FROM ventas
            WHERE id_pago = @pago
            """, conexion, transaccion);
        comando.Parameters.AddWithValue("@pago", idPago);
        await using MySqlDataReader lector = await comando.ExecuteReaderAsync();

        if (!await lector.ReadAsync())
        {
            return null;
        }

        return new Venta
        {
            Id = lector.GetInt32(0),
            IdReserva = lector.GetInt32(1),
            IdPago = lector.GetInt32(2),
            NombreUsuario = lector.GetString(3),
            IdModeloVehiculo = lector.GetInt32(4),
            NombreModelo = lector.GetString(5),
            Importe = LeerPrecio(lector, 6),
            FechaPagoUtc = DateTime.SpecifyKind(lector.GetDateTime(7), DateTimeKind.Utc),
            FechaRegistroUtc = DateTime.SpecifyKind(lector.GetDateTime(8), DateTimeKind.Utc)
        };
    }

    public async Task<bool> TieneReservasActivasAsync(int idModeloVehiculo)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            return await TieneReservasActivasAsync(conexion, null, idModeloVehiculo);
        }
        finally
        {
            _semaforo.Release();
        }
    }

    public async Task<string?> ObtenerErrorModificacionModeloVehiculoAsync(
        int idModeloVehiculo, string descripcion, decimal precio,
        int nuevoStock, string usuarioSolicitante)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            ModeloVehiculo? modelo = await ObtenerModeloAsync(
                conexion, null, idModeloVehiculo, bloquear: false);
            return modelo == null
                ? "El modelo de vehículo no existe."
                : ObtenerErrorModificacion(
                    modelo, descripcion, precio, nuevoStock, usuarioSolicitante);
        }
        finally
        {
            _semaforo.Release();
        }
    }

    public async Task<Resultado<string?>> ModificarModeloVehiculoAsync(
        int idModeloVehiculo, string descripcion, decimal precio,
        DateTime fechaEntregaPrometida, int nuevoStock,
        string nombreImagenNueva, string usuarioSolicitante)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            await using MySqlTransaction transaccion = await conexion.BeginTransactionAsync();
            ModeloVehiculo? modelo = await ObtenerModeloAsync(
                conexion, transaccion, idModeloVehiculo, bloquear: true);

            if (modelo == null)
            {
                return Resultado<string?>.Fallo("El modelo de vehículo no existe.");
            }

            string? error = ObtenerErrorModificacion(
                modelo, descripcion, precio, nuevoStock, usuarioSolicitante);
            if (error != null)
            {
                return Resultado<string?>.Fallo(error);
            }

            string? imagenAnterior = null;
            string imagenActual = modelo.NombreImagen;
            if (!string.IsNullOrWhiteSpace(nombreImagenNueva))
            {
                imagenAnterior = imagenActual;
                imagenActual = nombreImagenNueva;
            }

            using MySqlCommand actualizar = new MySqlCommand(
                """
                UPDATE modelos
                SET descripcion = @descripcion, precio = @precio,
                    fecha_entrega_prometida = @fecha, stock_inicial = @stock,
                    nombre_imagen = @imagen
                WHERE id = @id
                """, conexion, transaccion);
            actualizar.Parameters.AddWithValue("@descripcion", descripcion);
            actualizar.Parameters.AddWithValue("@precio", precio);
            actualizar.Parameters.AddWithValue("@fecha", fechaEntregaPrometida);
            actualizar.Parameters.AddWithValue("@stock", nuevoStock);
            actualizar.Parameters.AddWithValue("@imagen", imagenActual);
            actualizar.Parameters.AddWithValue("@id", idModeloVehiculo);
            await actualizar.ExecuteNonQueryAsync();

            await RegistrarActividadAsync(
                conexion, transaccion, usuarioSolicitante, TipoActividad.VehiculoModificado,
                $"Modificación del modelo {modelo.NombreModelo}");
            await transaccion.CommitAsync();
            return Resultado<string?>.Exito(imagenAnterior);
        }
        finally
        {
            _semaforo.Release();
        }
    }

    public async Task<string?> ObtenerNombreImagenDeModeloAsync(int idModelo)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            using MySqlCommand comando = new MySqlCommand(
                "SELECT nombre_imagen FROM modelos WHERE id = @id", conexion);
            comando.Parameters.AddWithValue("@id", idModelo);
            return (string?)await comando.ExecuteScalarAsync();
        }
        finally
        {
            _semaforo.Release();
        }
    }

    public async Task<Resultado<string?>> EliminarModeloVehiculoAsync(
        int idModeloVehiculo, string usuarioSolicitante)
    {
        await _semaforo.WaitAsync();
        try
        {
            await using MySqlConnection conexion = await AbrirConexionAsync();
            await using MySqlTransaction transaccion = await conexion.BeginTransactionAsync();
            ModeloVehiculo? modelo = await ObtenerModeloAsync(
                conexion, transaccion, idModeloVehiculo, bloquear: true);

            if (modelo == null)
            {
                return Resultado<string?>.Fallo("El modelo de vehículo no existe.");
            }

            if (modelo.CreadoPorUsuario != usuarioSolicitante)
            {
                return Resultado<string?>.Fallo(
                    "Solo el usuario que creó el modelo puede eliminarlo.");
            }

            if (await TieneReservasActivasAsync(conexion, transaccion, idModeloVehiculo))
            {
                return Resultado<string?>.Fallo(
                    "No se puede eliminar el modelo: existen reservas activas o ventas asociadas.");
            }

            // Las reservas Canceladas/Rechazadas retienen id y nombre históricos.
            using MySqlCommand borrar = new MySqlCommand(
                "DELETE FROM modelos WHERE id = @id", conexion, transaccion);
            borrar.Parameters.AddWithValue("@id", idModeloVehiculo);
            await borrar.ExecuteNonQueryAsync();

            await RegistrarActividadAsync(
                conexion, transaccion, usuarioSolicitante, TipoActividad.VehiculoEliminado,
                $"Baja del modelo {modelo.NombreModelo}");
            await transaccion.CommitAsync();
            return Resultado<string?>.Exito(modelo.NombreImagen);
        }
        finally
        {
            _semaforo.Release();
        }
    }

    // "ocupadas" son las unidades que ya no están disponibles: las reservas Confirmadas y las
    // Vendidas. Una venta sigue descontando su unidad del stock, igual que cuando era Confirmada.
    private const string ConsultaModelos =
        """
        SELECT m.id, m.nombre_modelo, m.descripcion, m.precio,
               m.fecha_entrega_prometida, m.stock_inicial, m.nombre_imagen,
               m.creado_por_usuario,
               (SELECT COUNT(*) FROM reservas r
                WHERE r.id_modelo_vehiculo = m.id
                  AND r.estado IN ('Confirmada', 'Vendida')) AS ocupadas
        FROM modelos m
        """;

    private static async Task<ModeloVehiculo?> ObtenerModeloAsync(
        MySqlConnection conexion, MySqlTransaction? transaccion,
        int id, bool bloquear)
    {
        string sql = ConsultaModelos + " WHERE m.id = @id" +
                     (bloquear ? " FOR UPDATE" : string.Empty);
        using MySqlCommand comando = new MySqlCommand(sql, conexion, transaccion);
        comando.Parameters.AddWithValue("@id", id);
        await using MySqlDataReader lector = await comando.ExecuteReaderAsync();
        return await lector.ReadAsync() ? LeerModelo(lector) : null;
    }

    private static ModeloVehiculo LeerModelo(MySqlDataReader lector)
    {
        int stock = lector.GetInt32(5);
        int ocupadas = checked((int)lector.GetInt64(8));
        return new ModeloVehiculo(
            lector.GetInt32(0), lector.GetString(1), lector.GetString(2),
            LeerPrecio(lector, 3), lector.GetDateTime(4), stock,
            stock - ocupadas, ocupadas,
            lector.GetString(6), lector.GetString(7));
    }

    // La columna es DECIMAL(58,28) y el valor llega con escala 28 (25000.5000…0).
    // Se quitan los ceros a la derecha bajando la escala solo mientras el valor no cambia.
    private static decimal LeerPrecio(MySqlDataReader lector, int columna)
    {
        decimal precio = lector.GetDecimal(columna);

        while (precio.Scale > 0 &&
               decimal.Round(precio, precio.Scale - 1) == precio)
        {
            precio = decimal.Round(precio, precio.Scale - 1);
        }

        return precio;
    }

    private static async Task<Reserva?> ObtenerReservaAsync(
        MySqlConnection conexion, MySqlTransaction transaccion,
        int id, string? nombreUsuario = null)
    {
        string sql =
            """
            SELECT id, nombre_usuario, id_modelo_vehiculo, nombre_modelo,
                   fecha_solicitud_utc, ultima_actualizacion_utc, estado, precio, pago_en_curso
            FROM reservas
            WHERE id = @id
            """;
        if (nombreUsuario != null)
        {
            sql += " AND nombre_usuario = @usuario";
        }

        sql += " FOR UPDATE";
        using MySqlCommand comando = new MySqlCommand(sql, conexion, transaccion);
        comando.Parameters.AddWithValue("@id", id);
        if (nombreUsuario != null)
        {
            comando.Parameters.AddWithValue("@usuario", nombreUsuario);
        }

        await using MySqlDataReader lector = await comando.ExecuteReaderAsync();
        return await lector.ReadAsync() ? LeerReserva(lector) : null;
    }

    private static Reserva LeerReserva(MySqlDataReader lector)
    {
        return new Reserva(
            lector.GetInt32(0), lector.GetString(1), lector.GetInt32(2),
            lector.GetString(3), DesdeUtc(lector.GetDateTime(4)),
            DesdeUtc(lector.GetDateTime(5)),
            Enum.Parse<EstadoReserva>(lector.GetString(6)),
            LeerPrecio(lector, 7),
            lector.GetBoolean(8));
    }

    private static async Task<bool> TieneReservasActivasAsync(
        MySqlConnection conexion, MySqlTransaction? transaccion, int idModelo)
    {
        using MySqlCommand comando = new MySqlCommand(
            """
            SELECT 1 FROM reservas
            WHERE id_modelo_vehiculo = @id
              AND estado IN ('Pendiente', 'Confirmada', 'Vendida')
            LIMIT 1
            """, conexion, transaccion);
        comando.Parameters.AddWithValue("@id", idModelo);
        return await comando.ExecuteScalarAsync() != null;
    }

    private static string? ObtenerErrorModificacion(
        ModeloVehiculo modelo, string descripcion, decimal precio,
        int nuevoStock, string usuarioSolicitante)
    {
        if (modelo.CreadoPorUsuario != usuarioSolicitante)
        {
            return "Solo el creador puede modificar este modelo.";
        }

        if (modelo.UnidadesDisponibles <= 0)
        {
            return "No quedan unidades disponibles para modificar el modelo.";
        }

        if (string.IsNullOrWhiteSpace(descripcion) ||
            descripcion.Contains('|') || descripcion.Contains('\n') ||
            descripcion.Contains('\r') || precio <= 0 || nuevoStock < 0)
        {
            return "Los datos nuevos del modelo no son válidos.";
        }

        if (nuevoStock != modelo.StockInicial &&
            nuevoStock <= modelo.UnidadesReservadas)
        {
            return $"El nuevo stock debe ser mayor que las unidades reservadas o vendidas ({modelo.UnidadesReservadas}).";
        }

        return null;
    }

    private static async Task ActualizarReservaAsync(
        MySqlConnection conexion, MySqlTransaction transaccion,
        int id, EstadoReserva estado, DateTime ahoraUtc)
    {
        using MySqlCommand comando = new MySqlCommand(
            """
            UPDATE reservas
            SET estado = @estado, ultima_actualizacion_utc = @fecha
            WHERE id = @id
            """, conexion, transaccion);
        comando.Parameters.AddWithValue("@estado", estado.ToString());
        comando.Parameters.AddWithValue("@fecha", ahoraUtc);
        comando.Parameters.AddWithValue("@id", id);
        await comando.ExecuteNonQueryAsync();
    }

    private static async Task MarcarPagoEnCursoAsync(
        MySqlConnection conexion, MySqlTransaction transaccion, int idReserva, bool enCurso)
    {
        using MySqlCommand comando = new MySqlCommand(
            "UPDATE reservas SET pago_en_curso = @enCurso WHERE id = @id",
            conexion, transaccion);
        comando.Parameters.AddWithValue("@enCurso", enCurso);
        comando.Parameters.AddWithValue("@id", idReserva);
        await comando.ExecuteNonQueryAsync();
    }

    private static async Task RegistrarActividadAsync(
        MySqlConnection conexion, MySqlTransaction transaccion,
        string nombreUsuario, TipoActividad tipo, string detalle)
    {
        using MySqlCommand comando = new MySqlCommand(
            """
            INSERT INTO historial_actividades
                (nombre_usuario, tipo_actividad, detalle, fecha_hora_utc)
            VALUES (@usuario, @tipo, @detalle, @fecha)
            """, conexion, transaccion);
        comando.Parameters.AddWithValue("@usuario", nombreUsuario);
        comando.Parameters.AddWithValue("@tipo", tipo.ToString());
        comando.Parameters.AddWithValue("@detalle", detalle);
        comando.Parameters.AddWithValue("@fecha", DateTime.UtcNow);
        await comando.ExecuteNonQueryAsync();
    }

    private static DateTime DesdeUtc(DateTime valor)
    {
        return DateTime.SpecifyKind(valor, DateTimeKind.Utc).ToLocalTime();
    }
}
