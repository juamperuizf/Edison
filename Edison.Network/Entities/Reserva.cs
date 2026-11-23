using System;
using System.Globalization;

namespace Edison.Network.Entities
{
    // Reserva de un vehículo hecha por un cliente
    public class Reserva
    {
        private const int CANTIDAD_CAMPOS = 9;

        public int Id { get; set; }
        public string NombreUsuario { get; set; }
        public int IdModeloVehiculo { get; set; }
        public string NombreModelo { get; set; } // se guarda acá también para no resolver el modelo en cada consulta
        public DateTime FechaSolicitud { get; set; }
        public DateTime UltimaActualizacion { get; set; }
        public EstadoReserva Estado { get; set; }

        // Precio del modelo en el momento de reservar (SP1). Queda copiado en la reserva para que
        // un cambio posterior en el precio del modelo no afecte a las reservas ya hechas.
        public decimal Precio { get; set; }

        // true mientras el servidor de pagos tiene un pago registrado y sin rechazar para esta
        // reserva (SP1): una reserva con pago asociado no se puede cancelar.
        public bool PagoEnCurso { get; set; }

        public Reserva()
        {
            Id = 0;
            NombreUsuario = string.Empty;
            IdModeloVehiculo = 0;
            NombreModelo = string.Empty;
            FechaSolicitud = DateTime.Now;
            UltimaActualizacion = DateTime.Now;
            Estado = EstadoReserva.Pendiente;
            Precio = 0m;
            PagoEnCurso = false;
        }

        public Reserva(int id, string nombreUsuario, int idModeloVehiculo, string nombreModelo,
            DateTime fechaSolicitud, DateTime ultimaActualizacion, EstadoReserva estado,
            decimal precio, bool pagoEnCurso)
        {
            Id = id;
            NombreUsuario = nombreUsuario;
            IdModeloVehiculo = idModeloVehiculo;
            NombreModelo = nombreModelo;
            FechaSolicitud = fechaSolicitud;
            UltimaActualizacion = ultimaActualizacion;
            Estado = estado;
            Precio = precio;
            PagoEnCurso = pagoEnCurso;
        }

        public override string ToString()
        {
            return $"Reserva #{Id} - {NombreUsuario} - {NombreModelo} - {Estado}";
        }

        // Formato: Id|NombreUsuario|IdModeloVehiculo|NombreModelo|FechaSolicitud|UltimaActualizacion|Estado|Precio|PagoEnCurso
        // Los dos últimos campos se agregaron al final para no mover los que ya existían.
        public string Serialize()
        {
            return string.Join("|",
                Id.ToString(CultureInfo.InvariantCulture),
                NombreUsuario,
                IdModeloVehiculo.ToString(CultureInfo.InvariantCulture),
                NombreModelo,
                FechaSolicitud.ToString("O", CultureInfo.InvariantCulture),
                UltimaActualizacion.ToString("O", CultureInfo.InvariantCulture),
                Estado.ToString(),
                Precio.ToString(CultureInfo.InvariantCulture),
                PagoEnCurso ? "1" : "0");
        }

        public static Reserva Deserialize(string data)
        {
            if (string.IsNullOrEmpty(data))
                throw new ArgumentException("La cadena no puede ser nula o vacía.", nameof(data));

            string[] p = data.Split('|');
            if (p.Length != CANTIDAD_CAMPOS)
                throw new FormatException("El formato de la cadena no corresponde a una Reserva.");

            return new Reserva(
                int.Parse(p[0], CultureInfo.InvariantCulture),
                p[1],
                int.Parse(p[2], CultureInfo.InvariantCulture),
                p[3],
                DateTime.Parse(p[4], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                DateTime.Parse(p[5], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                (EstadoReserva)Enum.Parse(typeof(EstadoReserva), p[6]),
                decimal.Parse(p[7], CultureInfo.InvariantCulture),
                p[8] == "1");
        }
    }
}
