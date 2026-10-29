using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using Edison.Network;
using Edison.Network.Entities;

namespace Edison.Client;

public class ClientService
{
    // Un solo stream para toda la conexión. Es el del TcpClient, que lo cierra
    // Program al salir.
    private readonly NetworkStream _stream;

    public ClientService(NetworkStream stream)
    {
        _stream = stream;
    }

    // Payload: usuario|contraseña
    public async Task RegistrarAsync(string nombreUsuario, string contrasena)
    {
        string credenciales =
            nombreUsuario + ProtocolConstants.SEPARATOR + contrasena;

        byte[] datos = Encoding.UTF8.GetBytes(credenciales);

        await EnviarSolicitudAsync(
            ProtocolConstants.CMD_REGISTRO_USUARIO,
            datos);
    }

    // Payload: usuario|contraseña. Devuelve el nombre de usuario que confirma
    // el servidor: la contraseña nunca vuelve en la respuesta.
    public async Task<string> LoginAsync(string nombreUsuario, string contrasena)
    {
        string credenciales =
            nombreUsuario + ProtocolConstants.SEPARATOR + contrasena;

        byte[] datos = Encoding.UTF8.GetBytes(credenciales);

        Frame respuesta = await EnviarSolicitudAsync(
            ProtocolConstants.CMD_LOGIN,
            datos);

        return Encoding.UTF8.GetString(respuesta.Data);
    }

    // Sin payload. Cierra la sesión de esta conexión en el servidor.
    public async Task LogoutAsync()
    {
        await EnviarSolicitudAsync(
            ProtocolConstants.CMD_LOGOUT,
            Array.Empty<byte>());
    }

    public async Task<List<ModeloVehiculo>> ListarVehiculosAsync()
    {
        Frame respuesta = await EnviarSolicitudAsync(
            ProtocolConstants.CMD_LISTAR_VEHICULOS,
            Array.Empty<byte>());

        string listado = Encoding.UTF8.GetString(respuesta.Data);

        List<ModeloVehiculo> vehiculos = new List<ModeloVehiculo>();

        if (string.IsNullOrEmpty(listado))
        {
            return vehiculos;
        }
        
        string[] lineas = listado.Split('\n');

        foreach (string linea in lineas)
        {
            if (!string.IsNullOrEmpty(linea))
            {
                ModeloVehiculo vehiculo = ModeloVehiculo.Deserialize(linea);
                vehiculos.Add(vehiculo);
            }
        }

        return vehiculos;
    }

    // Payload: idModelo. Devuelve la reserva recién creada, en estado Pendiente:
    // el servidor la confirma o la rechaza después, en segundo plano.
    public async Task<Reserva> ReservarAsync(int idModelo)
    {
        byte[] datos = Encoding.UTF8.GetBytes(
            idModelo.ToString(CultureInfo.InvariantCulture));

        Frame respuesta = await EnviarSolicitudAsync(
            ProtocolConstants.CMD_RESERVAR,
            datos);

        string reservaSerializada =
            Encoding.UTF8.GetString(respuesta.Data);

        return Reserva.Deserialize(reservaSerializada);
    }

    // Payload: idReserva. Devuelve la reserva ya en estado Cancelada.
    public async Task<Reserva> CancelarReservaAsync(int idReserva)
    {
        byte[] datos = Encoding.UTF8.GetBytes(
            idReserva.ToString(CultureInfo.InvariantCulture));

        Frame respuesta = await EnviarSolicitudAsync(
            ProtocolConstants.CMD_CANCELAR_RESERVA,
            datos);

        string reservaSerializada =
            Encoding.UTF8.GetString(respuesta.Data);

        return Reserva.Deserialize(reservaSerializada);
    }
    
    public async Task<List<ActividadHistorial>> MiHistorialAsync()
    {
        Frame respuesta = await EnviarSolicitudAsync(
            ProtocolConstants.CMD_HISTORIAL,
            Array.Empty<byte>());

        string texto = Encoding.UTF8.GetString(respuesta.Data);
        List<ActividadHistorial> actividades = new List<ActividadHistorial>();

        if (string.IsNullOrEmpty(texto))
        {
            return actividades;
        }

        string[] lineas = texto.Split(ProtocolConstants.LINE_SEPARATOR);

        foreach (string linea in lineas)
        {
            if (!string.IsNullOrEmpty(linea))
            {
                actividades.Add(ActividadHistorial.Deserialize(linea));
            }
        }

        return actividades;
    }
    
    // Sin payload. Respuesta: una reserva serializada por línea, o vacío si no hay.
    public async Task<List<Reserva>> MisReservasAsync()
    {
        Frame respuesta = await EnviarSolicitudAsync(
            ProtocolConstants.CMD_MIS_RESERVAS,
            Array.Empty<byte>());

        string listado = Encoding.UTF8.GetString(respuesta.Data);

        List<Reserva> reservas = new List<Reserva>();

        if (string.IsNullOrEmpty(listado))
        {
            return reservas;
        }

        string[] lineas = listado.Split(ProtocolConstants.LINE_SEPARATOR);

        foreach (string linea in lineas)
        {
            if (!string.IsNullOrEmpty(linea))
            {
                reservas.Add(Reserva.Deserialize(linea));
            }
        }

        return reservas;
    }

    public async Task<ModeloVehiculo> AltaVehiculoAsync(
        ModeloVehiculo modelo,
        string? rutaImagen)
    {
        byte[] metadata = Encoding.UTF8.GetBytes(modelo.Serialize());
        Frame respuesta = await EnviarSolicitudConImagenAsync(
            ProtocolConstants.CMD_ALTA_VEHICULO,
            metadata, rutaImagen);

        string modeloSerializado =
            Encoding.UTF8.GetString(respuesta.Data);

        return ModeloVehiculo.Deserialize(modeloSerializado);
    }
    
    // Payload: [4 bytes de largo de metadata][metadata UTF-8][bytes de imagen].
// Metadata: Id|Descripcion|Precio|FechaEntrega|Stock|NombreImagenNueva
    public async Task ModificarVehiculoAsync(
        int idModelo,
        string descripcion,
        decimal precio,
        DateTime fechaEntrega,
        int nuevoStock,
        string nombreImagenNueva,
        string? rutaImagenNueva)
    {
        string textoMetadata = string.Join(
            ProtocolConstants.SEPARATOR.ToString(),
            idModelo.ToString(CultureInfo.InvariantCulture),
            descripcion,
            precio.ToString(CultureInfo.InvariantCulture),
            fechaEntrega.ToString("O", CultureInfo.InvariantCulture),
            nuevoStock.ToString(CultureInfo.InvariantCulture),
            nombreImagenNueva);

        byte[] metadata = Encoding.UTF8.GetBytes(textoMetadata);
        await EnviarSolicitudConImagenAsync(
            ProtocolConstants.CMD_MODIFICAR_VEHICULO, metadata, rutaImagenNueva);
    }

    private async Task<Frame> EnviarSolicitudConImagenAsync(
        short comando, byte[] metadata, string? rutaImagen)
    {
        await using FileStream? imagen = rutaImagen == null ? null :
            new FileStream(rutaImagen, FileMode.Open, FileAccess.Read,
                FileShare.Read, StreamTransfer.BLOCK_SIZE, useAsync: true);

        long largoImagen = imagen?.Length ?? 0;
        long largoDatos = sizeof(int) + metadata.Length + largoImagen;
        if (largoDatos > ProtocolConstants.MAX_DATA_LENGTH)
            throw new InvalidOperationException("La imagen supera el tamaño permitido por el protocolo.");

        await Frame.SendHeaderAsync(_stream, ProtocolConstants.REQ, comando, largoDatos);
        var helper = new NetworkDataHelper(_stream);
        await helper.SendAsync(BitConverter.GetBytes(metadata.Length));
        await helper.SendAsync(metadata);
        if (imagen != null)
            await StreamTransfer.CopyExactlyAsync(imagen, _stream, largoImagen);

        return await RecibirRespuestaAsync(comando);
    }

    // Payload: ID del modelo. El usuario se obtiene de la sesión en el servidor.
    public async Task EliminarVehiculoAsync(int idModelo)
    {
        byte[] datos = Encoding.UTF8.GetBytes(
            idModelo.ToString(CultureInfo.InvariantCulture));

        await EnviarSolicitudAsync(
            ProtocolConstants.CMD_ELIMINAR_VEHICULO,
            datos);
    }
    
    private async Task<Frame> EnviarSolicitudAsync(short comando, byte[] datos)
    {
        Frame solicitud = new Frame(
            ProtocolConstants.REQ,
            comando,
            datos);

        await solicitud.SendAsync(_stream);

        return await RecibirRespuestaAsync(comando);
    }

    private async Task<Frame> RecibirRespuestaAsync(short comando)
    {
        Frame respuesta = await Frame.ReceiveAsync(_stream);

        if (respuesta.Header != ProtocolConstants.RES)
        {
            throw new InvalidDataException(
                "El servidor envió una trama que no es una respuesta.");
        }

        if (respuesta.Cmd != comando)
        {
            throw new InvalidDataException(
                "El servidor respondió con un comando distinto al solicitado.");
        }

        byte[] payload = InterpretarEstado(respuesta.Data);

        return new Frame(respuesta.Header, respuesta.Cmd, payload);
    }

    // Interpreta el estado ("OK" / "OK|<payload>" / "ER|<mensaje>") a nivel de bytes,
    // sin decodificar todo DATOS, para dejar el camino listo a payloads binarios.
    private static byte[] InterpretarEstado(byte[] datos)
    {
        byte[] prefijoOk = Encoding.UTF8.GetBytes(
            ProtocolConstants.STATUS_OK + ProtocolConstants.SEPARATOR);
        byte[] prefijoError = Encoding.UTF8.GetBytes(
            ProtocolConstants.STATUS_ERROR + ProtocolConstants.SEPARATOR);
        byte[] soloOk = Encoding.UTF8.GetBytes(ProtocolConstants.STATUS_OK);

        if (EmpiezaCon(datos, soloOk) && datos.Length == soloOk.Length)
        {
            return Array.Empty<byte>();
        }

        if (EmpiezaCon(datos, prefijoOk))
        {
            return datos.Skip(prefijoOk.Length).ToArray();
        }

        if (EmpiezaCon(datos, prefijoError))
        {
            string mensaje = Encoding.UTF8.GetString(datos, prefijoError.Length, datos.Length - prefijoError.Length);
            throw new InvalidOperationException(mensaje);
        }

        throw new InvalidDataException(
            "El servidor envió un código de respuesta desconocido.");
    }

    private static bool EmpiezaCon(byte[] datos, byte[] prefijo)
    {
        if (datos.Length < prefijo.Length)
        {
            return false;
        }

        for (int i = 0; i < prefijo.Length; i++)
        {
            if (datos[i] != prefijo[i])
            {
                return false;
            }
        }

        return true;
    }
    
    // Recibe la respuesta por bloques y publica el archivo solo cuando llegó completo.
    public async Task<string> DescargarImagenAsync(int idModelo, string carpeta)
    {
        byte[] pedido = Encoding.UTF8.GetBytes(
            idModelo.ToString(CultureInfo.InvariantCulture));

        await new Frame(ProtocolConstants.REQ,
            ProtocolConstants.CMD_DESCARGAR_IMAGEN, pedido).SendAsync(_stream);

        FrameHeader header = await Frame.ReceiveHeaderAsync(_stream);
        if (header.Header != ProtocolConstants.RES ||
            header.Cmd != ProtocolConstants.CMD_DESCARGAR_IMAGEN)
            throw new InvalidDataException("Respuesta de imagen inválida.");
        if (header.DataLength < 3)
            throw new InvalidDataException("Respuesta de imagen incompleta.");

        var helper = new NetworkDataHelper(_stream);
        string estado = Encoding.UTF8.GetString(await helper.ReceiveAsync(3));
        if (estado == "ER|")
        {
            string mensaje = Encoding.UTF8.GetString(
                await helper.ReceiveAsync(header.DataLength - 3));
            throw new InvalidOperationException(mensaje);
        }
        if (estado != "OK|" || header.DataLength < 3 + sizeof(int))
            throw new InvalidDataException("Estado de imagen inválido.");

        int largoNombre = BitConverter.ToInt32(
            await helper.ReceiveAsync(sizeof(int)), 0);
        if (largoNombre <= 0 || largoNombre > 255 ||
            largoNombre > header.DataLength - 3 - sizeof(int))
            throw new InvalidDataException("El largo del nombre de la imagen no es válido.");

        string nombreArchivo = Encoding.UTF8.GetString(await helper.ReceiveAsync(largoNombre));
        string extension = Path.GetExtension(nombreArchivo).ToLowerInvariant();
        if (extension != ".jpg" && extension != ".jpeg" && extension != ".png")
            throw new InvalidDataException("El servidor indicó una extensión de imagen no válida.");

        int largoImagen = header.DataLength - 3 - sizeof(int) - largoNombre;
        if (largoImagen <= 0)
            throw new InvalidDataException("El servidor envió una imagen vacía.");

        string nombreSalida = $"vehiculo-{idModelo}-{Guid.NewGuid():N}{extension}";
        string rutaSalida = Path.Combine(carpeta, nombreSalida);
        string temporal = rutaSalida + ".part";

        try
        {
            await using (FileStream archivo = new FileStream(temporal, FileMode.CreateNew,
                             FileAccess.Write, FileShare.None, StreamTransfer.BLOCK_SIZE, useAsync: true))
            {
                await StreamTransfer.CopyExactlyAsync(_stream, archivo, largoImagen);
            }

            File.Move(temporal, rutaSalida);
            return rutaSalida;
        }
        finally
        {
            try
            {
                File.Delete(temporal);
            }
            catch (IOException ex)
            {
                Console.WriteLine($"No se pudo borrar la descarga incompleta: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                Console.WriteLine($"Sin permiso para borrar la descarga incompleta: {ex.Message}");
            }
        }
    }
}
