using System.IO;
using System.Net.Sockets;
using System.Text;
using Edison.Network;
using Edison.Network.Entities;

namespace Edison.Client;

public class ClientService
{
    private readonly Socket _socket;

    public ClientService(Socket socket)
    {
        _socket = socket;
    }

    public void Registrar(string nombreUsuario, string contrasena)
    {
        Usuario usuario = new Usuario(
            nombreUsuario,
            contrasena,
            false);

        byte[] datos = Encoding.UTF8.GetBytes(usuario.Serialize());

        EnviarSolicitud(
            ProtocolConstants.CMD_REGISTRO_USUARIO,
            datos);
    }

    public Usuario Login(string nombreUsuario, string contrasena)
    {
        string credenciales = $"{nombreUsuario}|{contrasena}";
        byte[] datos = Encoding.UTF8.GetBytes(credenciales);

        Frame respuesta = EnviarSolicitud(
            ProtocolConstants.CMD_LOGIN,
            datos);

        string usuarioSerializado =
            Encoding.UTF8.GetString(respuesta.Data);

        return Usuario.Deserialize(usuarioSerializado);
    }
    
    public List<ModeloVehiculo> ListarVehiculos()
    {
        Frame respuesta = EnviarSolicitud(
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

    public ModeloVehiculo AltaVehiculo(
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

        Frame respuesta = EnviarSolicitud(
            ProtocolConstants.CMD_ALTA_VEHICULO,
            datos);

        string modeloSerializado =
            Encoding.UTF8.GetString(respuesta.Data);

        return ModeloVehiculo.Deserialize(modeloSerializado);
    }

    private Frame EnviarSolicitud(short comando, byte[] datos)
    {
        Frame solicitud = new Frame(
            ProtocolConstants.REQ,
            comando,
            datos);

        solicitud.Send(_socket);

        Frame respuesta = Frame.Receive(_socket);

        if (respuesta.Header != ProtocolConstants.RES)
        {
            throw new InvalidDataException(
                "El servidor envió una trama que no es una respuesta.");
        }

        if (respuesta.Cmd == ProtocolConstants.RES_ERROR)
        {
            string mensaje = Encoding.UTF8.GetString(respuesta.Data);

            throw new InvalidOperationException(mensaje);
        }

        if (respuesta.Cmd != ProtocolConstants.RES_OK)
        {
            throw new InvalidDataException(
                "El servidor envió un código de respuesta desconocido.");
        }

        return respuesta;
    }
}