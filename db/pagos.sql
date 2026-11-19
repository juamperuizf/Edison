-- Esquema del servidor de pagos. Vive en el mismo MySQL que el servidor principal, pero en una
-- base aparte (edison_pagos): cada servicio es dueño de sus tablas y no lee las del otro.
--
-- Con el volumen vacío lo ejecuta la imagen de MySQL al crear la base (ver compose.yaml). Sobre
-- una base que ya existe se puede correr a mano como root; es repetible (IF NOT EXISTS).

CREATE DATABASE IF NOT EXISTS edison_pagos
    CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;

GRANT ALL PRIVILEGES ON edison_pagos.* TO 'edison'@'%';

USE edison_pagos;

CREATE TABLE IF NOT EXISTS pagos (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    id_reserva INT NOT NULL,
    nombre_usuario VARCHAR(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin NOT NULL,
    -- Copia de los datos de la reserva al registrar el pago, para mostrarlos sin consultar al
    -- servidor principal cada vez.
    id_modelo INT NOT NULL,
    nombre_modelo VARCHAR(255) NOT NULL,
    importe DECIMAL(58, 28) NOT NULL,
    estado VARCHAR(16) NOT NULL,
    fecha_solicitud_utc DATETIME(6) NOT NULL,
    fecha_procesamiento_utc DATETIME(6) NULL,
    -- TRUE cuando el servidor principal confirmó que recibió la notificación del pago acreditado.
    notificado BOOLEAN NOT NULL DEFAULT FALSE,
    INDEX ix_pagos_usuario (nombre_usuario, id),
    INDEX ix_pagos_reserva (id_reserva, id),
    INDEX ix_pagos_pendientes_de_notificar (estado, notificado),
    CONSTRAINT ck_pagos_estado CHECK (estado IN ('Pendiente', 'Acreditado', 'Rechazado')),
    CONSTRAINT ck_pagos_importe CHECK (importe > 0)
);
