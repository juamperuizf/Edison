-- Migración de una base del Obligatorio 2 al esquema del Obligatorio 3 (SP1).
--
-- init.sql solo se ejecuta cuando el volumen de MySQL está vacío, así que una base que ya tiene
-- datos necesita este script. Se corre UNA sola vez (no es repetible: el ADD COLUMN falla si la
-- columna ya existe). Ver DOCKER.md para el comando.

-- 1) Precio en la reserva. Las reservas que ya existían toman el precio actual de su modelo, que es
--    el mejor dato disponible; si el modelo ya fue eliminado quedan en 0.
ALTER TABLE reservas
    ADD COLUMN precio DECIMAL(58, 28) NOT NULL DEFAULT 0,
    ADD COLUMN pago_en_curso BOOLEAN NOT NULL DEFAULT FALSE;

UPDATE reservas r
JOIN modelos m ON m.id = r.id_modelo_vehiculo
SET r.precio = m.precio;

-- El DEFAULT solo servía para poder agregar la columna NOT NULL sobre filas existentes.
ALTER TABLE reservas ALTER COLUMN precio DROP DEFAULT;

-- 2) Nuevo estado Vendida.
ALTER TABLE reservas DROP CHECK ck_reservas_estado;
ALTER TABLE reservas ADD CONSTRAINT ck_reservas_estado
    CHECK (estado IN ('Pendiente', 'Confirmada', 'Rechazada', 'Cancelada', 'Vendida'));

-- 3) Tabla de ventas (igual a la de init.sql).
CREATE TABLE ventas (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    id_reserva INT NOT NULL,
    id_pago INT NOT NULL,
    nombre_usuario VARCHAR(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin NOT NULL,
    id_modelo_vehiculo INT NOT NULL,
    nombre_modelo VARCHAR(255) NOT NULL,
    importe DECIMAL(58, 28) NOT NULL,
    fecha_pago_utc DATETIME(6) NOT NULL,
    fecha_registro_utc DATETIME(6) NOT NULL,
    UNIQUE KEY uq_ventas_reserva (id_reserva),
    UNIQUE KEY uq_ventas_pago (id_pago),
    INDEX ix_ventas_modelo (id_modelo_vehiculo),
    CONSTRAINT fk_ventas_reserva FOREIGN KEY (id_reserva)
        REFERENCES reservas (id),
    CONSTRAINT fk_ventas_usuario FOREIGN KEY (nombre_usuario)
        REFERENCES usuarios (nombre_usuario)
);
