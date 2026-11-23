using Edison.Pagos.Dominio;
using MySqlConnector;

namespace Edison.Pagos.Datos;

// Acceso a la tabla pagos. El servidor de pagos tiene su propio esquema (edison_pagos) dentro del
// mismo MySQL: es dueño de sus datos y no lee las tablas del servidor principal; lo que necesita
// saber de una reserva se lo pregunta por gRPC.
//
// Cada operación abre su propia conexión (el pool del driver las reutiliza), así que la clase no
// guarda estado y se puede compartir entre todos los requests.
public sealed class RepositorioPagos
{
    private const string COLUMNAS =
        "id, id_reserva, nombre_usuario, id_modelo, nombre_modelo, importe, estado, " +
        "fecha_solicitud_utc, fecha_procesamiento_utc, notificado";

    private readonly string _cadenaConexion;

    public RepositorioPagos(Configuracion configuracion)
    {
        _cadenaConexion = configuracion.CadenaConexion;
    }

    public async Task VerificarConexionAsync()
    {
        await using MySqlConnection conexion = await AbrirAsync();
        using MySqlCommand comando = new MySqlCommand("SELECT 1 FROM pagos LIMIT 1", conexion);
        await comando.ExecuteScalarAsync();
    }

    // Devuelve el pago con el id que le asignó la base.
    public async Task<Pago> InsertarAsync(Pago pago)
    {
        await using MySqlConnection conexion = await AbrirAsync();
        using MySqlCommand comando = new MySqlCommand(
            """
            INSERT INTO pagos
                (id_reserva, nombre_usuario, id_modelo, nombre_modelo, importe, estado,
                 fecha_solicitud_utc, notificado)
            VALUES
                (@reserva, @usuario, @modelo, @nombreModelo, @importe, @estado, @fecha, FALSE)
            """, conexion);
        comando.Parameters.AddWithValue("@reserva", pago.IdReserva);
        comando.Parameters.AddWithValue("@usuario", pago.NombreUsuario);
        comando.Parameters.AddWithValue("@modelo", pago.IdModelo);
        comando.Parameters.AddWithValue("@nombreModelo", pago.NombreModelo);
        comando.Parameters.AddWithValue("@importe", pago.Importe);
        comando.Parameters.AddWithValue("@estado", pago.Estado.ToString());
        comando.Parameters.AddWithValue("@fecha", pago.FechaSolicitudUtc);
        await comando.ExecuteNonQueryAsync();

        pago.Id = checked((int)comando.LastInsertedId);
        return pago;
    }

    public async Task<Pago?> ObtenerAsync(int id)
    {
        List<Pago> pagos = await ListarAsync("WHERE id = @valor", id);
        return pagos.Count == 0 ? null : pagos[0];
    }

    public Task<List<Pago>> ListarPorUsuarioAsync(string nombreUsuario)
    {
        return ListarAsync("WHERE nombre_usuario = @valor ORDER BY id DESC", nombreUsuario);
    }

    public Task<List<Pago>> ListarPorReservaAsync(int idReserva)
    {
        return ListarAsync("WHERE id_reserva = @valor ORDER BY id", idReserva);
    }

    // SGP4: pagos acreditados que el servidor principal todavía no confirmó haber recibido.
    public Task<List<Pago>> ListarAcreditadosSinNotificarAsync()
    {
        return ListarAsync(
            "WHERE estado = @valor AND notificado = FALSE ORDER BY id",
            EstadoPago.Acreditado.ToString());
    }

    // SGP2: pasa el pago de Pendiente a su estado final. El "AND estado = 'Pendiente'" hace que
    // la base decida: si dos pedidos procesan el mismo pago a la vez, solo uno modifica la fila.
    // Devuelve false si el pago ya no estaba Pendiente.
    public async Task<bool> MarcarProcesadoAsync(int id, EstadoPago resultado, DateTime fechaUtc)
    {
        await using MySqlConnection conexion = await AbrirAsync();
        using MySqlCommand comando = new MySqlCommand(
            """
            UPDATE pagos
            SET estado = @estado, fecha_procesamiento_utc = @fecha
            WHERE id = @id AND estado = 'Pendiente'
            """, conexion);
        comando.Parameters.AddWithValue("@estado", resultado.ToString());
        comando.Parameters.AddWithValue("@fecha", fechaUtc);
        comando.Parameters.AddWithValue("@id", id);
        return await comando.ExecuteNonQueryAsync() == 1;
    }

    public async Task MarcarNotificadoAsync(int id)
    {
        await using MySqlConnection conexion = await AbrirAsync();
        using MySqlCommand comando = new MySqlCommand(
            "UPDATE pagos SET notificado = TRUE WHERE id = @id", conexion);
        comando.Parameters.AddWithValue("@id", id);
        await comando.ExecuteNonQueryAsync();
    }

    // Todas las consultas filtran por un único valor: el filtro es texto fijo de esta clase y el
    // valor siempre viaja como parámetro, nunca concatenado.
    private async Task<List<Pago>> ListarAsync(string filtro, object valor)
    {
        await using MySqlConnection conexion = await AbrirAsync();
        using MySqlCommand comando = new MySqlCommand(
            $"SELECT {COLUMNAS} FROM pagos {filtro}", conexion);
        comando.Parameters.AddWithValue("@valor", valor);
        await using MySqlDataReader lector = await comando.ExecuteReaderAsync();

        List<Pago> pagos = new List<Pago>();
        while (await lector.ReadAsync())
        {
            pagos.Add(Leer(lector));
        }

        return pagos;
    }

    private static Pago Leer(MySqlDataReader lector)
    {
        return new Pago
        {
            Id = lector.GetInt32(0),
            IdReserva = lector.GetInt32(1),
            NombreUsuario = lector.GetString(2),
            IdModelo = lector.GetInt32(3),
            NombreModelo = lector.GetString(4),
            Importe = QuitarCerosDeEscala(lector.GetDecimal(5)),
            Estado = Enum.Parse<EstadoPago>(lector.GetString(6)),
            FechaSolicitudUtc = ComoUtc(lector.GetDateTime(7)),
            FechaProcesamientoUtc = lector.IsDBNull(8) ? null : ComoUtc(lector.GetDateTime(8)),
            Notificado = lector.GetBoolean(9)
        };
    }

    // La columna es DECIMAL(58,28): el valor llega como 25000.5000…0. Se baja la escala mientras
    // el número no cambie, para que el JSON muestre 25000.5 (mismo criterio que el servidor principal).
    private static decimal QuitarCerosDeEscala(decimal valor)
    {
        while (valor.Scale > 0 && decimal.Round(valor, valor.Scale - 1) == valor)
        {
            valor = decimal.Round(valor, valor.Scale - 1);
        }

        return valor;
    }

    // MySQL no guarda la zona horaria. Las fechas se escriben siempre en UTC, así que al leerlas
    // se marcan como UTC para que el JSON las serialice con la Z al final.
    private static DateTime ComoUtc(DateTime valor)
    {
        return DateTime.SpecifyKind(valor, DateTimeKind.Utc);
    }

    private async Task<MySqlConnection> AbrirAsync()
    {
        MySqlConnection conexion = new MySqlConnection(_cadenaConexion);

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
}
