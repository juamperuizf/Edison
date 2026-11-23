-- Datos de prueba para la corrección y la defensa. Se cargan UNA vez sobre una base recién creada,
-- como root porque escriben en las dos bases (edison y edison_pagos). El comando está en DOCKER.md,
-- sección "Datos de prueba".
--
-- Usuarios (la contraseña de todos es 1234): ana, beto y carla.
--
-- Qué deja preparado:
--   ana   - reserva #1 Confirmada (para pagar), #2 Confirmada con un precio anterior al actual
--           del modelo, #3 Cancelada.
--   beto  - reserva #4 Vendida (con su venta y su pago acreditado), #5 Rechazada.
--   carla - sin reservas. Es dueña de tres modelos: Model S y Model X tienen reservas de ana (la baja se
--           rechaza) y Edison Mini no tiene ninguna (la baja funciona). Los tres se pueden modificar.

USE edison;

INSERT INTO usuarios (nombre_usuario, contrasena) VALUES
    ('ana', '1234'),
    ('beto', '1234'),
    ('carla', '1234');

INSERT INTO modelos
    (id, nombre_modelo, descripcion, precio, fecha_entrega_prometida, stock_inicial, nombre_imagen, creado_por_usuario)
VALUES
    (1, 'Edison Model S', 'Sedán eléctrico de largo alcance', 79990.50, '2027-03-01 00:00:00', 5, '', 'carla'),
    (2, 'Edison Model X', 'SUV eléctrico de siete plazas', 99990.00, '2027-04-15 00:00:00', 3, '', 'carla'),
    (3, 'Edison Roadster', 'Deportivo de dos plazas', 189000.00, '2027-09-01 00:00:00', 1, '', 'ana'),
    (4, 'Edison City', 'Compacto urbano', 28500.00, '2027-02-01 00:00:00', 10, '', 'beto'),
    (5, 'Edison Mini', 'Urbano de dos plazas', 19900.00, '2027-05-01 00:00:00', 4, '', 'carla');

-- El precio de cada reserva es el del modelo cuando se reservó. La #2 quedó con un precio viejo
-- del Model X (95000): sirve para mostrar que un cambio de precio no afecta reservas ya hechas.
INSERT INTO reservas
    (id, nombre_usuario, id_modelo_vehiculo, nombre_modelo, fecha_solicitud_utc, ultima_actualizacion_utc, estado, precio, pago_en_curso)
VALUES
    (1, 'ana',  1, 'Edison Model S',  '2026-11-10 14:00:00', '2026-11-10 14:00:10', 'Confirmada', 79990.50, FALSE),
    (2, 'ana',  2, 'Edison Model X',  '2026-11-11 09:30:00', '2026-11-11 09:30:10', 'Confirmada', 95000.00, FALSE),
    (3, 'ana',  4, 'Edison City',     '2026-11-12 18:00:00', '2026-11-12 18:05:00', 'Cancelada',  28500.00, FALSE),
    (4, 'beto', 3, 'Edison Roadster', '2026-11-12 10:00:00', '2026-11-13 11:00:00', 'Vendida',   189000.00, FALSE),
    (5, 'beto', 3, 'Edison Roadster', '2026-11-12 10:00:05', '2026-11-12 10:00:15', 'Rechazada', 189000.00, FALSE);

INSERT INTO ventas
    (id, id_reserva, id_pago, nombre_usuario, id_modelo_vehiculo, nombre_modelo, importe, fecha_pago_utc, fecha_registro_utc)
VALUES
    (1, 4, 1, 'beto', 3, 'Edison Roadster', 189000.00, '2026-11-13 11:00:00', '2026-11-13 11:00:00');

INSERT INTO historial_actividades (nombre_usuario, tipo_actividad, detalle, fecha_hora_utc) VALUES
    ('carla', 'VehiculoCreado',    'Alta de modelo Edison Model S', '2026-11-09 12:00:00'),
    ('carla', 'VehiculoCreado',    'Alta de modelo Edison Model X', '2026-11-09 12:05:00'),
    ('carla', 'VehiculoCreado',    'Alta de modelo Edison Mini', '2026-11-09 12:10:00'),
    ('ana',   'VehiculoCreado',    'Alta de modelo Edison Roadster', '2026-11-09 13:00:00'),
    ('beto',  'VehiculoCreado',    'Alta de modelo Edison City', '2026-11-09 13:30:00'),
    ('ana',   'ReservaHecha',      'Reserva del modelo Edison Model S', '2026-11-10 14:00:00'),
    ('ana',   'ReservaConfirmada', 'Reserva #1 del modelo Edison Model S confirmada', '2026-11-10 14:00:10'),
    ('ana',   'ReservaHecha',      'Reserva del modelo Edison Model X', '2026-11-11 09:30:00'),
    ('ana',   'ReservaConfirmada', 'Reserva #2 del modelo Edison Model X confirmada', '2026-11-11 09:30:10'),
    ('ana',   'ReservaHecha',      'Reserva del modelo Edison City', '2026-11-12 18:00:00'),
    ('ana',   'ReservaCancelada',  'Reserva #3 del modelo Edison City cancelada', '2026-11-12 18:05:00'),
    ('beto',  'ReservaHecha',      'Reserva del modelo Edison Roadster', '2026-11-12 10:00:00'),
    ('beto',  'ReservaConfirmada', 'Reserva #4 del modelo Edison Roadster confirmada', '2026-11-12 10:00:10'),
    ('beto',  'ReservaHecha',      'Reserva del modelo Edison Roadster', '2026-11-12 10:00:05'),
    ('beto',  'ReservaRechazada',  'Reserva #5 rechazada: sin unidades disponibles', '2026-11-12 10:00:15'),
    ('beto',  'CompraRealizada',   'Compra del modelo Edison Roadster (reserva #4)', '2026-11-13 11:00:00');

USE edison_pagos;

-- El pago que generó la venta de la reserva #4.
INSERT INTO pagos
    (id, id_reserva, nombre_usuario, id_modelo, nombre_modelo, importe, estado, fecha_solicitud_utc, fecha_procesamiento_utc, notificado)
VALUES
    (1, 4, 'beto', 3, 'Edison Roadster', 189000.00, 'Acreditado', '2026-11-13 10:58:00', '2026-11-13 11:00:00', TRUE);
