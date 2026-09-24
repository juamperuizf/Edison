namespace Edison.Server;

// Estado de autenticación de UNA conexión (CR1). HandleClient crea una instancia por cliente como
// variable local y solo la usa el hilo que atiende a ese cliente: ningún otro hilo llega a tener
// una referencia a ella, así que no es estado compartido y no lleva lock (confinamiento al hilo).
// Por eso tampoco se guarda en DbContext ni en ninguna colección estática.
internal sealed class SesionCliente
{
    public string? NombreUsuario { get; private set; }

    public bool EstaAutenticada => NombreUsuario != null;

    // Si la conexión ya tenía sesión, la reemplaza por la del nuevo usuario
    public void Iniciar(string nombreUsuario)
    {
        NombreUsuario = nombreUsuario;
    }

    public void Cerrar()
    {
        NombreUsuario = null;
    }
}
