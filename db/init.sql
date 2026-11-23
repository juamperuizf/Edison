CREATE TABLE usuarios (
    nombre_usuario VARCHAR(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin PRIMARY KEY,
    contrasena TEXT CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin NOT NULL
);

CREATE TABLE modelos (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    nombre_modelo VARCHAR(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin NOT NULL,
    descripcion TEXT NOT NULL,
    precio DECIMAL(58, 28) NOT NULL,
    fecha_entrega_prometida DATETIME(6) NOT NULL,
    stock_inicial INT NOT NULL,
    nombre_imagen VARCHAR(255) NOT NULL DEFAULT '',
    creado_por_usuario VARCHAR(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin NOT NULL,
    UNIQUE KEY uq_modelos_nombre_exacto (nombre_modelo),
    CONSTRAINT fk_modelos_creador FOREIGN KEY (creado_por_usuario)
        REFERENCES usuarios (nombre_usuario),
    CONSTRAINT ck_modelos_precio CHECK (precio > 0),
    CONSTRAINT ck_modelos_stock CHECK (stock_inicial >= 0)
);

CREATE TABLE reservas (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    nombre_usuario VARCHAR(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin NOT NULL,
    id_modelo_vehiculo INT NOT NULL,
    nombre_modelo VARCHAR(255) NOT NULL,
    fecha_solicitud_utc DATETIME(6) NOT NULL,
    ultima_actualizacion_utc DATETIME(6) NOT NULL,
    estado VARCHAR(16) NOT NULL,
    -- Precio del modelo al momento de reservar: no cambia aunque después cambie el del modelo.
    precio DECIMAL(58, 28) NOT NULL,
    -- TRUE mientras el servidor de pagos tiene un pago registrado y sin rechazar para la reserva.
    pago_en_curso BOOLEAN NOT NULL DEFAULT FALSE,
    INDEX ix_reservas_usuario_fecha (nombre_usuario, fecha_solicitud_utc, id),
    INDEX ix_reservas_modelo_estado (id_modelo_vehiculo, estado),
    INDEX ix_reservas_estado_fecha (estado, fecha_solicitud_utc, id),
    CONSTRAINT fk_reservas_usuario FOREIGN KEY (nombre_usuario)
        REFERENCES usuarios (nombre_usuario),
    CONSTRAINT ck_reservas_estado CHECK (estado IN ('Pendiente', 'Confirmada', 'Rechazada', 'Cancelada', 'Vendida'))
);

-- Una venta por reserva y por pago. Las dos claves únicas son la última defensa contra ventas
-- duplicadas: aunque llegue dos veces la misma notificación de pago, el segundo INSERT falla.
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

CREATE TABLE historial_actividades (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    nombre_usuario VARCHAR(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_bin NOT NULL,
    tipo_actividad VARCHAR(32) NOT NULL,
    detalle TEXT NOT NULL,
    fecha_hora_utc DATETIME(6) NOT NULL,
    INDEX ix_historial_usuario_id (nombre_usuario, id),
    CONSTRAINT fk_historial_usuario FOREIGN KEY (nombre_usuario)
        REFERENCES usuarios (nombre_usuario)
);
