namespace Edison.Client;

// Señal de que el usuario escribió /volver (o se terminó la entrada) y hay que regresar
// al menú. Es una excepción propia y no OperationCanceledException porque esa es la
// excepción de la cancelación de tareas (TaskCanceledException hereda de ella): si el
// menú la atrapara para /volver, se tragaría también una cancelación real de una operación.
public class VolverAlMenuException : Exception
{
    public VolverAlMenuException()
        : base("Volviendo al menú.")
    {
    }
}
