using System;
using System.Globalization;

namespace Edison.Network.Entities
{
    // Modelo de vehículo publicado en el catálogo de EDISON
    public class ModeloVehiculo
    {
        public int Id { get; set; }
        public string NombreModelo { get; set; } // único dentro del catálogo
        public string Descripcion { get; set; }
        public decimal Precio { get; set; }
        public DateTime FechaEntregaPrometida { get; set; }
        public int StockInicial { get; set; }
        public int UnidadesDisponibles { get; set; }
        public int UnidadesReservadas { get; set; }
        public string NombreImagen { get; set; } // ruta relativa de la foto en el servidor, opcional
        public string CreadoPorUsuario { get; set; }

        public ModeloVehiculo()
        {
            Id = 0;
            NombreModelo = string.Empty;
            Descripcion = string.Empty;
            Precio = 0m;
            FechaEntregaPrometida = DateTime.MinValue;
            StockInicial = 0;
            UnidadesDisponibles = 0;
            UnidadesReservadas = 0;
            NombreImagen = string.Empty;
            CreadoPorUsuario = string.Empty;
        }

        public ModeloVehiculo(int id, string nombreModelo, string descripcion, decimal precio,
            DateTime fechaEntregaPrometida, int stockInicial, int unidadesDisponibles,
            int unidadesReservadas, string nombreImagen, string creadoPorUsuario)
        {
            Id = id;
            NombreModelo = nombreModelo;
            Descripcion = descripcion;
            Precio = precio;
            FechaEntregaPrometida = fechaEntregaPrometida;
            StockInicial = stockInicial;
            UnidadesDisponibles = unidadesDisponibles;
            UnidadesReservadas = unidadesReservadas;
            NombreImagen = nombreImagen ?? string.Empty;
            CreadoPorUsuario = creadoPorUsuario;
        }

        public bool TieneReservasActivas()
        {
            return UnidadesReservadas > 0;
        }

        // Regla de negocio: no se puede bajar el stock ni eliminar el modelo si tiene reservas activas
        public bool PuedeModificarseOEliminarse()
        {
            return !TieneReservasActivas();
        }

        public override string ToString()
        {
            return $"[{Id}] {NombreModelo} - ${Precio:0.00} - Disponibles: {UnidadesDisponibles}/{StockInicial}";
        }

        // Formato: Id|NombreModelo|Descripcion|Precio|FechaEntregaPrometida|StockInicial|UnidadesDisponibles|UnidadesReservadas|NombreImagen|CreadoPorUsuario
        public string Serialize()
        {
            return string.Join("|",
                Id.ToString(CultureInfo.InvariantCulture),
                NombreModelo,
                Descripcion,
                Precio.ToString(CultureInfo.InvariantCulture),
                FechaEntregaPrometida.ToString("O", CultureInfo.InvariantCulture),
                StockInicial.ToString(CultureInfo.InvariantCulture),
                UnidadesDisponibles.ToString(CultureInfo.InvariantCulture),
                UnidadesReservadas.ToString(CultureInfo.InvariantCulture),
                NombreImagen,
                CreadoPorUsuario);
        }

        public static ModeloVehiculo Deserialize(string data)
        {
            if (string.IsNullOrEmpty(data))
                throw new ArgumentException("La cadena no puede ser nula o vacía.", nameof(data));

            string[] p = data.Split('|');
            if (p.Length != 10)
                throw new FormatException("El formato de la cadena no corresponde a un ModeloVehiculo.");

            return new ModeloVehiculo(
                int.Parse(p[0], CultureInfo.InvariantCulture),
                p[1],
                p[2],
                decimal.Parse(p[3], CultureInfo.InvariantCulture),
                DateTime.Parse(p[4], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                int.Parse(p[5], CultureInfo.InvariantCulture),
                int.Parse(p[6], CultureInfo.InvariantCulture),
                int.Parse(p[7], CultureInfo.InvariantCulture),
                p[8],
                p[9]);
        }
    }
}
