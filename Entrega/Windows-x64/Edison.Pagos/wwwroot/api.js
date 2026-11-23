export class ErrorApi extends Error {
    constructor(estado, mensaje) {
        super(mensaje);
        this.estado = estado;
    }
}

export async function pedirApi(ruta, { token, ...opciones } = {}) {
    const headers = new Headers(opciones.headers);
    if (token) {
        headers.set("Authorization", "Bearer " + token);
    }
    const respuesta = await fetch(ruta, { ...opciones, headers });
    if (respuesta.status === 204) {
        return null;
    }

    const datos = await respuesta.json().catch(() => null);
    if (!respuesta.ok) {
        throw new ErrorApi(respuesta.status, datos?.error ?? "No se pudo completar la solicitud.");
    }
    return datos;
}
