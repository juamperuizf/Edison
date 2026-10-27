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
    INDEX ix_reservas_usuario_fecha (nombre_usuario, fecha_solicitud_utc, id),
    INDEX ix_reservas_modelo_estado (id_modelo_vehiculo, estado),
    INDEX ix_reservas_estado_fecha (estado, fecha_solicitud_utc, id),
    CONSTRAINT fk_reservas_usuario FOREIGN KEY (nombre_usuario)
        REFERENCES usuarios (nombre_usuario),
    CONSTRAINT ck_reservas_estado CHECK (estado IN ('Pendiente', 'Confirmada', 'Rechazada', 'Cancelada'))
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
