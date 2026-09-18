using System;
using System.Globalization;

namespace Edison.Network.Entities
{
    // Reserva de un vehículo hecha por un cliente
    public class Reserva
    {
        public int Id { get; set; }
        public string NombreUsuario { get; set; }
        public int IdModeloVehiculo { get; set; }
        public string NombreModelo { get; set; } // se guarda acá también para no resolver el modelo en cada consulta
        public DateTime FechaSolicitud { get; set; }
        public DateTime UltimaActualizacion { get; set; }
        public EstadoReserva Estado { get; set; }

        public Reserva()
        {
            Id = 0;
            NombreUsuario = string.Empty;
            IdModeloVehiculo = 0;
            NombreModelo = string.Empty;
            FechaSolicitud = DateTime.Now;
            UltimaActualizacion = DateTime.Now;
            Estado = EstadoReserva.Pendiente;
        }

        public Reserva(int id, string nombreUsuario, int idModeloVehiculo, string nombreModelo,
            DateTime fechaSolicitud, DateTime ultimaActualizacion, EstadoReserva estado)
        {
            Id = id;
            NombreUsuario = nombreUsuario;
            IdModeloVehiculo = idModeloVehiculo;
            NombreModelo = nombreModelo;
            FechaSolicitud = fechaSolicitud;
            UltimaActualizacion = ultimaActualizacion;
            Estado = estado;
        }

        public override string ToString()
        {
            return $"Reserva #{Id} - {NombreUsuario} - {NombreModelo} - {Estado}";
        }

        // Formato: Id|NombreUsuario|IdModeloVehiculo|NombreModelo|FechaSolicitud|UltimaActualizacion|Estado
        public string Serialize()
        {
            return string.Join("|",
                Id.ToString(CultureInfo.InvariantCulture),
                NombreUsuario,
                IdModeloVehiculo.ToString(CultureInfo.InvariantCulture),
                NombreModelo,
                FechaSolicitud.ToString("O", CultureInfo.InvariantCulture),
                UltimaActualizacion.ToString("O", CultureInfo.InvariantCulture),
                Estado.ToString());
        }

        public static Reserva Deserialize(string data)
        {
            if (string.IsNullOrEmpty(data))
                throw new ArgumentException("La cadena no puede ser nula o vacía.", nameof(data));

            string[] p = data.Split('|');
            if (p.Length != 7)
                throw new FormatException("El formato de la cadena no corresponde a una Reserva.");

            return new Reserva(
                int.Parse(p[0], CultureInfo.InvariantCulture),
                p[1],
                int.Parse(p[2], CultureInfo.InvariantCulture),
                p[3],
                DateTime.Parse(p[4], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                DateTime.Parse(p[5], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                (EstadoReserva)Enum.Parse(typeof(EstadoReserva), p[6]));
        }
    }
}
