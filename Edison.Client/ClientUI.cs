using System.Globalization;
using System.IO;
using Edison.Network.Entities;

namespace Edison.Client;

public class ClientUI
{
    private const string FORMATO_FECHA_HORA = "dd/MM/yyyy HH:mm:ss";
    private const string COMANDO_VOLVER = "/volver";

    private readonly ClientService _servicio;
    // Nombre del usuario con sesión abierta en el servidor; null si no hay sesión
    private string? _usuarioActual;
    private bool _salir;

    public ClientUI(ClientService servicio)
    {
        _servicio = servicio;
    }

    // Lo que espera a la red o al disco se hace con await. Console.ReadLine queda
    // sincrónico porque .NET no tiene lectura asincrónica de consola.
    public async Task EjecutarAsync()
    {
        while (!_salir)
        {
            try
            {
                if (_usuarioActual == null)
                {
                    await MostrarMenuPublicoAsync();
                }
                else
                {
                    await MostrarMenuAutenticadoAsync(_usuarioActual);
                }
            }
            catch (InvalidOperationException ex)
            {
                Console.WriteLine($"No se pudo completar: {ex.Message}");
            }
            catch (VolverAlMenuException)
            {
                Console.WriteLine("Volviendo al menú.");
            }
        }
    }

    private async Task MostrarMenuPublicoAsync()
    {
        Console.WriteLine();
        Console.WriteLine("--- EDISON ---");
        Console.WriteLine("1 - Registrarse");
        Console.WriteLine("2 - Iniciar sesión");
        Console.WriteLine("0 - Salir");
        Console.Write("Opción: ");

        string? opcion = Console.ReadLine();

        switch (opcion)
        {
            case "1":
                await RegistrarAsync();
                break;

            case "2":
                await IniciarSesionAsync();
                break;

            case "0":
            case null:
                _salir = true;
                break;

            default:
                Console.WriteLine("Opción inválida.");
                break;
        }
    }

    private async Task MostrarMenuAutenticadoAsync(string usuario)
    {
        Console.WriteLine();
        Console.WriteLine($"--- Sesión de {usuario} ---");
        // Numeración fija, acordada entre los dos integrantes: las opciones que
        // todavía no existen ya tienen su número reservado para no renumerar después.
        Console.WriteLine("1 - Buscar vehículos");
        Console.WriteLine("2 - Consultar vehículo");
        Console.WriteLine("3 - Dar de alta un vehículo");
        Console.WriteLine("4 - Modificar vehículo");
        Console.WriteLine("5 - Eliminar vehículo");
        Console.WriteLine("6 - Reservar vehículo");
        Console.WriteLine("7 - Cancelar reserva");
        Console.WriteLine("8 - Mis reservas");
        Console.WriteLine("9 - Historial");
        Console.WriteLine("10 - Cerrar sesión");
        Console.WriteLine("0 - Salir");
        Console.Write("Opción: ");

        string? opcion = Console.ReadLine();

        switch (opcion)
        {
            case "1":
                await BuscarVehiculosAsync();
                break;

            case "2":
                await ConsultarVehiculoAsync();
                break;

            case "3":
                await AltaVehiculoAsync(usuario);
                break;

            case "4":
                await ModificarVehiculoAsync(usuario);
                break;

            case "5":
                await EliminarVehiculoAsync(usuario);
                break;

            case "6":
                await ReservarVehiculoAsync();
                break;

            case "7":
                await CancelarReservaAsync();
                break;

            case "8":
                await MisReservasAsync();
                break;

            case "9":
                await MostrarHistorialAsync();
                break;

            case "10":
                await CerrarSesionAsync();
                break;

            case "0":
            case null:
                _salir = true;
                break;

            default:
                Console.WriteLine("Opción inválida.");
                break;
        }
    }

    private async Task RegistrarAsync()
    {
        Console.WriteLine();
        Console.WriteLine("--- Registro ---");

        string nombreUsuario = LeerCampo("Nombre de usuario: ");
        string contrasena = LeerCampo("Contraseña: ");

        await _servicio.RegistrarAsync(nombreUsuario, contrasena);

        Console.WriteLine(
            "Usuario registrado correctamente. Ya podés iniciar sesión.");
    }

    private async Task IniciarSesionAsync()
    {
        Console.WriteLine();
        Console.WriteLine("--- Login ---");

        string nombreUsuario = LeerCampo("Nombre de usuario: ");
        string contrasena = LeerCampo("Contraseña: ");

        _usuarioActual = await _servicio.LoginAsync(nombreUsuario, contrasena);

        Console.WriteLine($"Bienvenido, {_usuarioActual}.");
    }

    private async Task CerrarSesionAsync()
    {
        // Si el servidor responde ER se muestra el motivo, pero la sesión local se
        // limpia igual: quedarse "logueado" en el cliente sin poder cerrar sería peor.
        // SocketException no se atrapa: si se cayó la conexión tiene que seguir subiendo.
        try
        {
            await _servicio.LogoutAsync();
        }
        catch (InvalidOperationException ex)
        {
            Console.WriteLine($"El servidor no pudo cerrar la sesión: {ex.Message}");
        }
        finally
        {
            _usuarioActual = null;

            Console.WriteLine("Sesión cerrada.");
        }
    }
    private async Task BuscarVehiculosAsync()
    {
        Console.WriteLine();
        Console.WriteLine("--- Buscar vehículos disponibles ---");
        Console.WriteLine("Escribí /volver en cualquier pregunta para regresar al menú.");
        Console.WriteLine("Presioná Enter para omitir un filtro.");

        string nombre = LeerEntrada("Nombre del modelo contiene: ").Trim();

        decimal? precioMaximo = null;
        // El filtro queda resuelto con un precio válido o con Enter; en este
        // último caso precioMaximo sigue en null y no se filtra por precio.
        bool precioResuelto = false;

        while (!precioResuelto)
        {
            string texto = LeerEntrada(
                "Precio máximo, con punto decimal (ejemplo: 25000.50): ").Trim();

            if (texto.Length == 0)
            {
                precioResuelto = true;
            }
            else
            {
                try
                {
                    decimal precio = decimal.Parse(
                        texto,
                        NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture);

                    if (precio > 0)
                    {
                        precioMaximo = precio;
                        precioResuelto = true;
                    }
                }
                catch (FormatException)
                {
                    // Se muestra el mismo mensaje para formato inválido y valor no positivo.
                }
                catch (OverflowException)
                {
                    // Se vuelve a pedir un precio representable.
                }

                if (!precioResuelto)
                {
                    Console.WriteLine("Ingresá un precio mayor que cero o Enter para omitir.");
                }
            }
        }

        int? unidadesMinimas = null;
        // Igual que el precio: Enter deja unidadesMinimas en null y omite el filtro.
        bool unidadesResueltas = false;

        while (!unidadesResueltas)
        {
            string texto = LeerEntrada("Unidades disponibles mínimas: ").Trim();

            if (texto.Length == 0)
            {
                unidadesResueltas = true;
            }
            else
            {
                try
                {
                    int unidades = int.Parse(
                        texto,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture);

                    if (unidades > 0)
                    {
                        unidadesMinimas = unidades;
                        unidadesResueltas = true;
                    }
                }
                catch (FormatException)
                {
                    // Se vuelve a pedir un número entero.
                }
                catch (OverflowException)
                {
                    // Se vuelve a pedir un número representable.
                }

                if (!unidadesResueltas)
                {
                    Console.WriteLine("Ingresá un entero mayor que cero o Enter para omitir.");
                }
            }
        }

        List<ModeloVehiculo> todos = await _servicio.ListarVehiculosAsync();
        List<ModeloVehiculo> encontrados = new List<ModeloVehiculo>();

        foreach (ModeloVehiculo vehiculo in todos)
        {
            if (vehiculo.UnidadesDisponibles <= 0)
            {
                continue;
            }

            if (nombre.Length > 0 &&
                !vehiculo.NombreModelo.Contains(
                    nombre, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (precioMaximo != null &&
                vehiculo.Precio > precioMaximo.Value)
            {
                continue;
            }

            if (unidadesMinimas != null &&
                vehiculo.UnidadesDisponibles < unidadesMinimas.Value)
            {
                continue;
            }

            encontrados.Add(vehiculo);
        }

        if (encontrados.Count == 0)
        {
            Console.WriteLine("No hay vehículos disponibles que cumplan esos filtros.");
            return;
        }

        Console.WriteLine();
        Console.WriteLine($"Resultados: {encontrados.Count}");

        foreach (ModeloVehiculo vehiculo in encontrados)
        {
            Console.WriteLine(vehiculo);
        }
    }
    
    private async Task EliminarVehiculoAsync(string usuario)
    {
        Console.WriteLine();
        Console.WriteLine("--- Eliminar vehículo ---");

        List<ModeloVehiculo> todos = await _servicio.ListarVehiculosAsync();
        List<ModeloVehiculo> propios = new List<ModeloVehiculo>();

        foreach (ModeloVehiculo vehiculo in todos)
        {
            if (vehiculo.CreadoPorUsuario == usuario)
            {
                propios.Add(vehiculo);
            }
        }

        if (propios.Count == 0)
        {
            Console.WriteLine("No tenés vehículos creados.");
            return;
        }

        foreach (ModeloVehiculo vehiculo in propios)
        {
            Console.WriteLine(vehiculo);
        }

        ModeloVehiculo elegido = ElegirVehiculo(
            propios, "ID del vehículo a eliminar (/volver para regresar): ");

        string respuesta = LeerEntrada(
            $"¿Confirmás la baja de {elegido.NombreModelo}? (s/n): ");

        if (!respuesta.Trim().Equals("s", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("Baja cancelada.");
            return;
        }

        await _servicio.EliminarVehiculoAsync(elegido.Id);
        Console.WriteLine("Vehículo eliminado correctamente.");
    }

    private static ModeloVehiculo ElegirVehiculo(
        List<ModeloVehiculo> vehiculos, string mensaje)
    {
        ModeloVehiculo? elegido = null;
        bool vehiculoEncontrado = false;

        while (!vehiculoEncontrado)
        {
            int id = LeerId(mensaje);

            // Los IDs son únicos, así que recorrer la lista entera da el mismo
            // resultado que cortar en la primera coincidencia.
            foreach (ModeloVehiculo vehiculo in vehiculos)
            {
                if (vehiculo.Id == id)
                {
                    elegido = vehiculo;
                    vehiculoEncontrado = true;
                }
            }

            if (!vehiculoEncontrado)
            {
                Console.WriteLine("Elegí un ID que aparezca en el listado.");
            }
        }

        // El bucle solo termina con un vehículo asignado; el compilador no
        // puede deducirlo a partir de la bandera.
        return elegido!;
    }
    
    private async Task ReservarVehiculoAsync()
    {
        Console.WriteLine();
        Console.WriteLine("--- Reservar vehículo ---");

        List<ModeloVehiculo> todos = await _servicio.ListarVehiculosAsync();
        List<ModeloVehiculo> disponibles = new List<ModeloVehiculo>();

        foreach (ModeloVehiculo vehiculo in todos)
        {
            if (vehiculo.UnidadesDisponibles > 0)
            {
                disponibles.Add(vehiculo);
            }
        }
        
        if (disponibles.Count == 0)
        {
            Console.WriteLine("No hay vehículos con unidades disponibles.");
            return;
        }
        
        foreach (ModeloVehiculo vehiculo in disponibles)
        {
            Console.WriteLine(
                $"[{vehiculo.Id}] {vehiculo.NombreModelo} - " +
                $"Precio: ${vehiculo.Precio:0.00} - " +
                $"Quedan: {vehiculo.UnidadesDisponibles}");
        }

        ModeloVehiculo elegido = ElegirVehiculo(
            disponibles, "ID del modelo a reservar (/volver para regresar): ");
        
        string respuesta = LeerEntrada(
            $"¿Solicitar una reserva de {elegido.NombreModelo}? (s/n): ");

        if (!respuesta.Trim().Equals("s", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("Reserva cancelada antes de enviarla.");
            return;
        }

        // Si el servidor responde ER, el InvalidOperationException lo muestra EjecutarAsync
        Reserva reserva = await _servicio.ReservarAsync(elegido.Id);

        Console.WriteLine(
            $"Reserva #{reserva.Id} del modelo {reserva.NombreModelo} creada: {reserva.Estado}. " +
            "Se procesa en unos segundos; consultá el estado en 'Mis reservas'.");
    }

    private async Task MisReservasAsync()
    {
        List<Reserva> reservas = await _servicio.MisReservasAsync();

        Console.WriteLine();
        Console.WriteLine("--- Mis reservas ---");

        if (reservas.Count == 0)
        {
            Console.WriteLine("No tenés reservas.");
            return;
        }

        foreach (Reserva reserva in reservas)
        {
            Console.WriteLine(FormatearReserva(reserva));
        }
    }

    private async Task CancelarReservaAsync()
    {
        List<Reserva> reservas = await _servicio.MisReservasAsync();

        // Solo se ofrecen las que el servidor permite cancelar
        List<Reserva> cancelables = reservas
            .Where(r => r.Estado == EstadoReserva.Pendiente ||
                        r.Estado == EstadoReserva.Confirmada)
            .ToList();

        Console.WriteLine();
        Console.WriteLine("--- Cancelar reserva ---");

        if (cancelables.Count == 0)
        {
            Console.WriteLine("No tenés reservas para cancelar.");
            return;
        }

        foreach (Reserva reserva in cancelables)
        {
            Console.WriteLine(FormatearReserva(reserva));
        }

        int idReserva = LeerId("ID de la reserva a cancelar (/volver para regresar): ");

        // Si el servidor responde ER, el InvalidOperationException lo muestra EjecutarAsync
        Reserva cancelada = await _servicio.CancelarReservaAsync(idReserva);

        Console.WriteLine(
            $"Reserva #{cancelada.Id} del modelo {cancelada.NombreModelo} cancelada.");
    }

    // Mismo formato de línea en "Mis reservas" y en "Cancelar reserva"
    private static string FormatearReserva(Reserva reserva)
    {
        string solicitada = reserva.FechaSolicitud.ToString(
            FORMATO_FECHA_HORA, CultureInfo.InvariantCulture);
        string actualizada = reserva.UltimaActualizacion.ToString(
            FORMATO_FECHA_HORA, CultureInfo.InvariantCulture);

        return $"#{reserva.Id} - {reserva.NombreModelo} - solicitada {solicitada} - " +
               $"{reserva.Estado} - última actualización {actualizada}";
    }

    private async Task AltaVehiculoAsync(string usuario)
    {
        Console.WriteLine();
        Console.WriteLine("--- Alta de vehículo ---");
        Console.WriteLine("(/volver para regresar)");

        string nombre = LeerCampo("Nombre del modelo: ");
        string descripcion = LeerCampo("Descripción: ");
        decimal precio = LeerPrecio();
        DateTime fechaEntrega = LeerFechaEntrega();
        int stock = LeerStock();

        string nombreImagen = string.Empty;
        byte[] imagen = Array.Empty<byte>();

        string entrada = LeerEntrada(
            "Ruta de imagen JPG o PNG (Enter sin imagen): ");

        // Si no se ingresa una ruta manda el vehículo sin imagen
        if (!string.IsNullOrWhiteSpace(entrada))
        {
            string ruta = entrada.Trim();
            ruta = ruta.Trim('"');

            // Este try-catch cubre la lectura del archivo nada mas
            try
            {
                if (!File.Exists(ruta))
                {
                    Console.WriteLine(
                        "No existe ese archivo. El alta no fue enviada.");
                    return;
                }

                string extension = Path.GetExtension(ruta);
                extension = extension.ToLowerInvariant();

                if (extension != ".jpg" &&
                    extension != ".jpeg" &&
                    extension != ".png")
                {
                    Console.WriteLine(
                        "Seleccioná un archivo JPG o PNG. El alta no fue enviada.");
                    return;
                }

                imagen = await File.ReadAllBytesAsync(ruta);

                if (imagen.Length == 0)
                {
                    Console.WriteLine(
                        "El archivo está vacío. El alta no fue enviada.");
                    return;
                }

                string identificador = Guid.NewGuid().ToString("N");
                nombreImagen = identificador + extension;
            }
            catch (UnauthorizedAccessException)
            {
                Console.WriteLine(
                    "No tenés permiso para leer la imagen. El alta no fue enviada.");
                return;
            }
            catch (IOException ex)
            {
                Console.WriteLine(
                    $"No se pudo leer la imagen: {ex.Message}. El alta no fue enviada.");
                return;
            }
            catch (ArgumentException ex)
            {
                Console.WriteLine(
                    $"La ruta no es válida: {ex.Message}. El alta no fue enviada.");
                return;
            }
            catch (NotSupportedException ex)
            {
                Console.WriteLine(
                    $"La ruta no es compatible: {ex.Message}. El alta no fue enviada.");
                return;
            }
        }

        ModeloVehiculo modelo = new ModeloVehiculo
        {
            NombreModelo = nombre,
            Descripcion = descripcion,
            Precio = precio,
            FechaEntregaPrometida = fechaEntrega,
            StockInicial = stock,
            NombreImagen = nombreImagen,
            // El servidor lo pisa con el usuario de la sesión; se completa
            // igual para que el modelo viaje con todos sus campos.
            CreadoPorUsuario = usuario
        };

        // Aca se envia 
        ModeloVehiculo creado = await _servicio.AltaVehiculoAsync(modelo, imagen);

        Console.WriteLine(
            $"Vehículo registrado correctamente. ID asignado: {creado.Id}");

        Console.WriteLine(creado);
    }
    
    private async Task ModificarVehiculoAsync(string usuario)
{
    Console.WriteLine();
    Console.WriteLine("--- Modificar vehículo ---");
    Console.WriteLine("Escribí /volver en cualquier pregunta para regresar al menú.");

    List<ModeloVehiculo> todos = await _servicio.ListarVehiculosAsync();
    List<ModeloVehiculo> modificables = new List<ModeloVehiculo>();

    foreach (ModeloVehiculo vehiculo in todos)
    {
        if (vehiculo.CreadoPorUsuario == usuario &&
            vehiculo.UnidadesDisponibles > 0)
        {
            modificables.Add(vehiculo);
        }
    }

    if (modificables.Count == 0)
    {
        Console.WriteLine("No tenés vehículos con unidades disponibles para modificar.");
        return;
    }

    foreach (ModeloVehiculo vehiculo in modificables)
    {
        Console.WriteLine(vehiculo);
    }

    ModeloVehiculo elegido = ElegirVehiculo(
        modificables, "ID del vehículo a modificar: ");

    Console.WriteLine($"Modelo: {elegido.NombreModelo}");
    Console.WriteLine($"Descripción actual: {elegido.Descripcion}");
    Console.WriteLine($"Precio actual: {elegido.Precio}");
    Console.WriteLine(
        $"Fecha actual: {elegido.FechaEntregaPrometida:dd/MM/yyyy}");
    Console.WriteLine($"Stock actual: {elegido.StockInicial}");
    Console.WriteLine(
        "Ingresá todos los valores nuevos. Si alguno no cambia, repetí el actual.");

    string descripcion = LeerCampo("Nueva descripción: ");
    decimal precio = LeerPrecio();
    DateTime fechaEntrega = LeerFechaEntrega();
    int nuevoStock = LeerStock();

    string nombreImagenNueva = string.Empty;
    byte[] imagenNueva = Array.Empty<byte>();

    string entrada = LeerEntrada(
        "Ruta de imagen JPG o PNG (Enter para conservar la actual): ");

    if (!string.IsNullOrWhiteSpace(entrada))
    {
        string ruta = entrada.Trim().Trim('"');

        try
        {
            if (!File.Exists(ruta))
            {
                Console.WriteLine("No existe ese archivo. No se envió la modificación.");
                return;
            }

            string extension = Path.GetExtension(ruta).ToLowerInvariant();

            if (extension != ".jpg" &&
                extension != ".jpeg" &&
                extension != ".png")
            {
                Console.WriteLine(
                    "Seleccioná un JPG o PNG. No se envió la modificación.");
                return;
            }

            imagenNueva = await File.ReadAllBytesAsync(ruta);

            if (imagenNueva.Length == 0)
            {
                Console.WriteLine(
                    "La imagen está vacía. No se envió la modificación.");
                return;
            }

            nombreImagenNueva = Guid.NewGuid().ToString("N") + extension;
        }
        catch (UnauthorizedAccessException)
        {
            Console.WriteLine(
                "No tenés permiso para leer la imagen. No se envió la modificación.");
            return;
        }
        catch (IOException ex)
        {
            Console.WriteLine(
                $"No se pudo leer la imagen: {ex.Message}. No se envió la modificación.");
            return;
        }
        catch (ArgumentException ex)
        {
            Console.WriteLine(
                $"La ruta no es válida: {ex.Message}. No se envió la modificación.");
            return;
        }
        catch (NotSupportedException ex)
        {
            Console.WriteLine(
                $"La ruta no es compatible: {ex.Message}. No se envió la modificación.");
            return;
        }
    }

    string confirmacion = LeerEntrada("¿Guardar estos cambios? (s/n): ");

    if (!confirmacion.Trim().Equals("s", StringComparison.OrdinalIgnoreCase))
    {
        Console.WriteLine("Modificación cancelada.");
        return;
    }

    await _servicio.ModificarVehiculoAsync(
        elegido.Id,
        descripcion,
        precio,
        fechaEntrega,
        nuevoStock,
        nombreImagenNueva,
        imagenNueva);

    Console.WriteLine("Vehículo modificado correctamente.");
}

    private async Task MostrarHistorialAsync()
    {
        List<ActividadHistorial> actividades = await _servicio.MiHistorialAsync();

        Console.WriteLine();
        Console.WriteLine("--- Mi historial ---");

        if (actividades.Count == 0)
        {
            Console.WriteLine("No tenés actividades registradas.");
            return;
        }

        foreach (ActividadHistorial actividad in actividades)
        {
            string fecha = actividad.FechaHora.ToString(
                FORMATO_FECHA_HORA, CultureInfo.InvariantCulture);

            Console.WriteLine(
                $"{fecha} - {actividad.TipoActividad}: {actividad.Detalle}");
        }
    }
    
    private async Task ConsultarVehiculoAsync()
{
    Console.WriteLine();
    Console.WriteLine("--- Consultar vehículo ---");
    Console.WriteLine("Escribí /volver para regresar al menú.");

    List<ModeloVehiculo> vehiculos = await _servicio.ListarVehiculosAsync();

    if (vehiculos.Count == 0)
    {
        Console.WriteLine("No hay vehículos registrados.");
        return;
    }

    foreach (ModeloVehiculo vehiculo in vehiculos)
    {
        Console.WriteLine(vehiculo);
    }

    ModeloVehiculo elegido = ElegirVehiculo(
        vehiculos, "ID del vehículo a consultar: ");

    Console.WriteLine();
    Console.WriteLine($"ID: {elegido.Id}");
    Console.WriteLine($"Modelo: {elegido.NombreModelo}");
    Console.WriteLine($"Descripción: {elegido.Descripcion}");
    Console.WriteLine($"Precio: ${elegido.Precio:0.00}");
    Console.WriteLine(
        $"Entrega prometida: {elegido.FechaEntregaPrometida:dd/MM/yyyy}");
    Console.WriteLine($"Stock inicial: {elegido.StockInicial}");
    Console.WriteLine($"Disponibles: {elegido.UnidadesDisponibles}");
    Console.WriteLine($"Reservadas: {elegido.UnidadesReservadas}");
    Console.WriteLine($"Creado por: {elegido.CreadoPorUsuario}");

    if (string.IsNullOrWhiteSpace(elegido.NombreImagen))
    {
        Console.WriteLine("Este vehículo no tiene imagen.");
        return;
    }

    string respuesta = LeerEntrada("¿Descargar la imagen? (s/n): ");

    if (!respuesta.Trim().Equals("s", StringComparison.OrdinalIgnoreCase))
    {
        return;
    }

    string entrada = LeerEntrada(
        "Carpeta destino (Enter para la carpeta actual): ").Trim().Trim('"');

    string carpeta;

    try
    {
        carpeta = entrada.Length == 0
            ? Environment.CurrentDirectory
            : Path.GetFullPath(entrada);
    }
    catch (ArgumentException)
    {
        Console.WriteLine("La ruta de destino no es válida.");
        return;
    }
    catch (NotSupportedException)
    {
        Console.WriteLine("La ruta de destino no es compatible.");
        return;
    }

    if (!Directory.Exists(carpeta))
    {
        Console.WriteLine("La carpeta de destino no existe.");
        return;
    }

    var descarga = await _servicio.DescargarImagenAsync(elegido.Id);
    string extension = Path.GetExtension(descarga.NombreArchivo)
        .ToLowerInvariant();

    if (extension != ".jpg" &&
        extension != ".jpeg" &&
        extension != ".png")
    {
        Console.WriteLine("El servidor indicó una extensión de imagen no válida.");
        return;
    }

    string nombreSalida =
        $"vehiculo-{elegido.Id}-{Guid.NewGuid():N}{extension}";

    string rutaSalida = Path.Combine(carpeta, nombreSalida);

    try
    {
        await File.WriteAllBytesAsync(rutaSalida, descarga.Datos);
        Console.WriteLine($"Imagen guardada en: {rutaSalida}");
    }
    catch (UnauthorizedAccessException)
    {
        BorrarDescargaParcial(rutaSalida);
        Console.WriteLine("No tenés permiso para guardar en esa carpeta.");
    }
    catch (IOException ex)
    {
        BorrarDescargaParcial(rutaSalida);
        Console.WriteLine($"No se pudo guardar la imagen: {ex.Message}");
    }
}
    
    private static void BorrarDescargaParcial(string ruta)
    {
        try
        {
            File.Delete(ruta);
        }
        catch (IOException ex)
        {
            Console.WriteLine(
                $"No se pudo borrar la descarga incompleta: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.WriteLine(
                $"Sin permiso para borrar la descarga incompleta: {ex.Message}");
        }
    }
    
    private static decimal LeerPrecio()
    {
        decimal precio = 0;
        bool precioValido = false;

        while (!precioValido)
        {
            string texto = LeerCampo(
                "Precio, usando punto para decimales (ejemplo: 25000.50): ");

            try
            {
                precio = decimal.Parse(
                    texto,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture);

                if (precio > 0)
                {
                    precioValido = true;
                }
                else
                {
                    Console.WriteLine("El precio debe ser mayor que cero.");
                }
            }
            catch (FormatException)
            {
                Console.WriteLine(
                    "Ingresá un precio válido, con punto decimal y sin separadores de miles.");
            }
            catch (OverflowException)
            {
                Console.WriteLine("El precio ingresado es demasiado grande.");
            }
        }

        return precio;
    }

    private static DateTime LeerFechaEntrega()
    {
        DateTime fecha = DateTime.MinValue;
        bool fechaValida = false;

        while (!fechaValida)
        {
            string texto = LeerCampo(
                "Fecha de entrega prometida (dd/MM/yyyy): ");

            try
            {
                fecha = DateTime.ParseExact(
                    texto,
                    "dd/MM/yyyy",
                    CultureInfo.InvariantCulture);

                fechaValida = true;
            }
            catch (FormatException)
            {
                Console.WriteLine(
                    "Ingresá una fecha válida, por ejemplo: 25/12/2026.");
            }
        }

        return fecha;
    }

    private static int LeerStock()
    {
        int stock = 0;
        bool stockValido = false;

        while (!stockValido)
        {
            string texto = LeerCampo("Stock inicial: ");

            try
            {
                stock = int.Parse(texto);

                if (stock >= 0)
                {
                    stockValido = true;
                }
                else
                {
                    Console.WriteLine("El stock no puede ser negativo.");
                }
            }
            catch (FormatException)
            {
                Console.WriteLine("Ingresá un número entero.");
            }
            catch (OverflowException)
            {
                Console.WriteLine("El stock ingresado es demasiado grande.");
            }
        }

        return stock;
    }

    // Bucle con bandera en vez de while (true): termina cuando se ingresa un
    // entero mayor que cero. El texto se lee con LeerCampo (no vacío, sin '|').
    private static int LeerId(string mensaje)
    {
        int id = 0;
        bool idValido = false;

        while (!idValido)
        {
            string texto = LeerCampo(mensaje);

            if (int.TryParse(
                    texto,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out id) &&
                id > 0)
            {
                idValido = true;
            }
            else
            {
                Console.WriteLine("Ingresá un número entero mayor que cero.");
            }
        }

        return id;
    }
    
    private static string LeerEntrada(string mensaje)
    {
        Console.Write(mensaje);
        string? valor = Console.ReadLine();

        if (valor == null ||
            valor.Trim().Equals(COMANDO_VOLVER, StringComparison.OrdinalIgnoreCase))
        {
            throw new VolverAlMenuException();
        }

        return valor;
    }

    private static string LeerCampo(string mensaje)
    {
        string valor = string.Empty;
        bool campoValido = false;

        while (!campoValido)
        {
            valor = LeerEntrada(mensaje);

            if (string.IsNullOrWhiteSpace(valor))
            {
                Console.WriteLine("El campo no puede estar vacío.");
            }
            else if (valor.Contains('|'))
            {
                // '|' es el separador de campos del protocolo.
                Console.WriteLine("El campo no puede contener '|'.");
            }
            else
            {
                campoValido = true;
            }
        }

        return valor;
    }
    
}