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
        byte[] imagen)
    {
        byte[] metadata = Encoding.UTF8.GetBytes(modelo.Serialize());
        byte[] largoMetadata = BitConverter.GetBytes(metadata.Length);

        byte[] datos = new byte[
            largoMetadata.Length + metadata.Length + imagen.Length];

        largoMetadata.CopyTo(datos, 0);

        metadata.CopyTo(datos, largoMetadata.Length);

        imagen.CopyTo(datos, largoMetadata.Length + metadata.Length);

        Frame respuesta = await EnviarSolicitudAsync(
            ProtocolConstants.CMD_ALTA_VEHICULO,
            datos);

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
        byte[] imagenNueva)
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
        byte[] largoMetadata = BitConverter.GetBytes(metadata.Length);

        byte[] datos = new byte[
            largoMetadata.Length + metadata.Length + imagenNueva.Length];

        largoMetadata.CopyTo(datos, 0);
        metadata.CopyTo(datos, largoMetadata.Length);
        imagenNueva.CopyTo(datos, largoMetadata.Length + metadata.Length);

        await EnviarSolicitudAsync(ProtocolConstants.CMD_MODIFICAR_VEHICULO, datos);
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
    
    // Devuelve el nombre actual del archivo y sus bytes.
    public async Task<(string NombreArchivo, byte[] Datos)> DescargarImagenAsync(int idModelo)
    {
        byte[] pedido = Encoding.UTF8.GetBytes(
            idModelo.ToString(CultureInfo.InvariantCulture));

        Frame respuesta = await EnviarSolicitudAsync(
            ProtocolConstants.CMD_DESCARGAR_IMAGEN,
            pedido);

        byte[] datos = respuesta.Data;

        if (datos.Length < sizeof(int))
        {
            throw new InvalidDataException(
                "Falta el largo del nombre de la imagen.");
        }

        int largoNombre = BitConverter.ToInt32(datos, 0);

        if (largoNombre <= 0 || largoNombre > datos.Length - sizeof(int))
        {
            throw new InvalidDataException(
                "El largo del nombre de la imagen no es válido.");
        }

        string nombreArchivo = Encoding.UTF8.GetString(
            datos, sizeof(int), largoNombre);

        int inicioImagen = sizeof(int) + largoNombre;
        byte[] imagen = new byte[datos.Length - inicioImagen];

        if (imagen.Length == 0)
        {
            throw new InvalidDataException(
                "El servidor envió una imagen vacía.");
        }

        Array.Copy(datos, inicioImagen, imagen, 0, imagen.Length);

        return (nombreArchivo, imagen);
    }
}