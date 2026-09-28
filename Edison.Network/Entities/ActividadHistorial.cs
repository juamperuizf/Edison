using System;
using System.Globalization;

namespace Edison.Network.Entities
{
    // Tipos de actividad que se registran en el historial del sistema (CR10)
    public enum TipoActividad
    {
        InicioSesion,
        VehiculoCreado,
        VehiculoModificado,
        VehiculoEliminado,
        ReservaHecha,
        ReservaConfirmada,
        ReservaRechazada,
        ReservaCancelada,
        CompraRealizada
    }

    // Registro del historial de actividad de un usuario dentro del sistema
    public class ActividadHistorial
    {
        public int Id { get; set; }
        public string NombreUsuario { get; set; }
        public TipoActividad TipoActividad { get; set; }
        public string Detalle { get; set; }
        public DateTime FechaHora { get; set; }

        public ActividadHistorial()
        {
            Id = 0;
            NombreUsuario = string.Empty;
            TipoActividad = TipoActividad.InicioSesion;
            Detalle = string.Empty;
            FechaHora = DateTime.Now;
        }

        public ActividadHistorial(int id, string nombreUsuario, TipoActividad tipoActividad, string detalle, DateTime fechaHora)
        {
            Id = id;
            NombreUsuario = nombreUsuario;
            TipoActividad = tipoActividad;
            Detalle = detalle;
            FechaHora = fechaHora;
        }

        public override string ToString()
        {
            return $"[{FechaHora:g}] {NombreUsuario} - {TipoActividad}: {Detalle}";
        }

        // Formato: Id|NombreUsuario|TipoActividad|Detalle|FechaHora
        public string Serialize()
        {
            return string.Join("|",
                Id.ToString(CultureInfo.InvariantCulture),
                NombreUsuario,
                TipoActividad.ToString(),
                Detalle,
                FechaHora.ToString("O", CultureInfo.InvariantCulture));
        }

        public static ActividadHistorial Deserialize(string data)
        {
            if (string.IsNullOrEmpty(data))
                throw new ArgumentException("La cadena no puede ser nula o vacía.", nameof(data));

            string[] p = data.Split('|');
            if (p.Length != 5)
                throw new FormatException("El formato de la cadena no corresponde a un ActividadHistorial.");

            return new ActividadHistorial(
                int.Parse(p[0], CultureInfo.InvariantCulture),
                p[1],
                (TipoActividad)Enum.Parse(typeof(TipoActividad), p[2]),
                p[3],
                DateTime.Parse(p[4], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
        }
    }
}
