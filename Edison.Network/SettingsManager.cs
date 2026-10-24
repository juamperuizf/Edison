using System.Configuration;

namespace Edison.Network;

public static class SettingsManager
{
    private static string? Get(string clave)
    {
        return Environment.GetEnvironmentVariable(clave);
    }

    public static string Read(string clave)
    {
        string? valor = Get(clave);

        if (string.IsNullOrEmpty(valor))
        {
            throw new ConfigurationErrorsException(
                $"Falta la variable de entorno '{clave}'");
        }

        return valor;
    }

    public static string Read(string clave, string defecto)
    {
        string? valor = Get(clave);

        return string.IsNullOrEmpty(valor) ? defecto : valor;
    }
}
