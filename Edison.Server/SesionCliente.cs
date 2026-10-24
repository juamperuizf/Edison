namespace Edison.Server;

// Estado de autenticación de UNA conexión (CR1). HandleClientAsync crea una instancia por cliente como
// variable local y solo la usa la tarea que atiende a esa conexión, que procesa los pedidos de a uno.
// Aunque la continuación de un await pueda correr en otro hilo del pool, nunca hay dos accesos a la
// vez y ninguna otra tarea llega a tener una referencia a ella, así que no es estado compartido y no
// lleva lock. Por eso tampoco se guarda en DbContext ni en ninguna colección estática.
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
