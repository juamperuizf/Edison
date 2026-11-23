import { ErrorApi, pedirApi } from "./api.js";

// CWP4: mis reservas confirmadas, pedir el pago de una y ver el estado de los pagos.

const seccion = document.querySelector("#mis-pagos");
const reservas = document.querySelector("#reservas");
const pagos = document.querySelector("#pagos");
const mensajeReservas = document.querySelector("#mensaje-reservas");
const mensajePagos = document.querySelector("#mensaje-pagos");
const aviso = document.querySelector("#aviso-pagos");
const actualizar = document.querySelector("#actualizar-pagos");
const formatoPrecio = new Intl.NumberFormat("es-UY", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

let sesion = null;

actualizar.addEventListener("click", () => {
    mostrarAviso("");
    actualizarPagos();
});

// sesion: { token, cancelacion } de catalogo.js. alVencer se llama si la API responde 401.
export function iniciarPagos(actual, alVencer) {
    sesion = { ...actual, alVencer };
    seccion.hidden = false;
    mensajeReservas.textContent = "Cargando reservas…";
    actualizarPagos();
}

export function detenerPagos() {
    sesion = null;
    reservas.replaceChildren();
    pagos.replaceChildren();
    mensajeReservas.textContent = "";
    mensajePagos.textContent = "";
    mostrarAviso("");
    seccion.hidden = true;
}

export async function actualizarPagos() {
    const actual = sesion;
    if (!actual) return;
    try {
        const [datosReservas, datosPagos] = await Promise.all([
            pedirApi("/api/reservas", { token: actual.token, signal: actual.cancelacion.signal, cache: "no-store" }),
            pedirApi("/api/pagos", { token: actual.token, signal: actual.cancelacion.signal, cache: "no-store" })
        ]);
        if (sesion !== actual) return;
        mostrarReservas(datosReservas);
        mostrarPagos(datosPagos);
    } catch (error) {
        manejarError(actual, error);
    }
}

function mostrarReservas(datos) {
    reservas.replaceChildren();
    for (const reserva of datos) {
        const fila = reservas.insertRow();
        fila.insertCell().textContent = "#" + reserva.id;
        fila.insertCell().textContent = reserva.nombreModelo;
        celdaNumero(fila, "$ " + formatoPrecio.format(reserva.precio));
        fila.insertCell().textContent = reserva.pagoEnCurso ? reserva.estado + " (pago en curso)" : reserva.estado;

        // Solo una reserva Confirmada y sin un pago en curso admite pedir un pago.
        const acciones = fila.insertCell();
        acciones.className = "acciones";
        if (reserva.estado === "Confirmada" && !reserva.pagoEnCurso) {
            acciones.append(boton("Pagar", () => pedirPago(reserva.id)));
        }
    }
    mensajeReservas.textContent = datos.length === 0
        ? "No tenés reservas. Se hacen desde el cliente de consola."
        : "";
}

function mostrarPagos(datos) {
    pagos.replaceChildren();
    for (const pago of datos) {
        const fila = pagos.insertRow();
        fila.insertCell().textContent = "#" + pago.id;
        fila.insertCell().textContent = "#" + pago.idReserva;
        fila.insertCell().textContent = pago.nombreModelo;
        celdaNumero(fila, "$ " + formatoPrecio.format(pago.importe));
        fila.insertCell().textContent = pago.estado === "Acreditado" && !pago.notificado
            ? "Acreditado (venta sin confirmar)"
            : pago.estado;

        // El procesamiento es simulado: "Procesar" deja que el servidor sortee el resultado y los
        // otros dos lo eligen, para poder mostrar los dos caminos.
        const acciones = fila.insertCell();
        acciones.className = "acciones";
        if (pago.estado === "Pendiente") {
            acciones.append(
                boton("Procesar", () => procesarPago(pago.id)),
                boton("Acreditar", () => procesarPago(pago.id, "Acreditado"), "secundario"),
                boton("Rechazar", () => procesarPago(pago.id, "Rechazado"), "secundario"));
        }
    }
    mensajePagos.textContent = datos.length === 0 ? "Todavía no pediste ningún pago." : "";
}

async function pedirPago(idReserva) {
    const actual = sesion;
    if (!actual) return;
    mostrarAviso("");
    try {
        const pago = await pedirApi("/api/pagos", {
            method: "POST",
            token: actual.token,
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ idReserva })
        });
        mostrarAviso("Pago #" + pago.id + " registrado. Falta procesarlo.");
    } catch (error) {
        manejarError(actual, error);
    }
    await actualizarPagos();
}

async function procesarPago(idPago, resultado) {
    const actual = sesion;
    if (!actual) return;
    mostrarAviso("");
    try {
        const opciones = { method: "POST", token: actual.token };
        if (resultado) {
            opciones.headers = { "Content-Type": "application/json" };
            opciones.body = JSON.stringify({ resultado });
        }
        const pago = await pedirApi("/api/pagos/" + idPago + "/procesamientos", opciones);
        mostrarAviso(pago.estado === "Acreditado"
            ? "Pago #" + pago.id + " acreditado."
            : "Pago #" + pago.id + " rechazado. Podés pedir otro pago para la reserva.");
    } catch (error) {
        manejarError(actual, error);
    }
    await actualizarPagos();
}

function manejarError(actual, error) {
    if (sesion !== actual || error.name === "AbortError") return;
    if (error.estado === 401) {
        actual.alVencer("La sesión venció. Volvé a iniciar sesión.");
        return;
    }
    mostrarAviso(error instanceof ErrorApi ? error.message : "No se pudo conectar con el servidor. Intentá de nuevo.", true);
}

function celdaNumero(fila, texto) {
    const celda = fila.insertCell();
    celda.className = "numero";
    celda.textContent = texto;
}

function boton(texto, alHacerClic, clase) {
    const elemento = document.createElement("button");
    elemento.type = "button";
    elemento.textContent = texto;
    if (clase) elemento.className = clase;
    elemento.addEventListener("click", async () => {
        elemento.disabled = true;
        await alHacerClic();
    });
    return elemento;
}

function mostrarAviso(texto, esError = false) {
    aviso.textContent = texto;
    aviso.classList.toggle("error", esError);
    aviso.hidden = texto.length === 0;
}
