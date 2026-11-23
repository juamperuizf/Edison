import { ErrorApi, pedirApi } from "./api.js";
import { actualizarPagos, detenerPagos, iniciarPagos } from "./pagos.js";

const formulario = document.querySelector("#formulario");
const entrar = document.querySelector("#entrar");
const salir = document.querySelector("#salir");
const ingreso = document.querySelector("#ingreso");
const cuenta = document.querySelector("#cuenta");
const usuarioActivo = document.querySelector("#usuario-activo");
const catalogo = document.querySelector("#catalogo");
const modelos = document.querySelector("#modelos");
const mensajeCatalogo = document.querySelector("#mensaje-catalogo");
const estadoConexion = document.querySelector("#estado-conexion");
const errorIngreso = document.querySelector("#error-ingreso");
const errorCatalogo = document.querySelector("#error-catalogo");
const formatoPrecio = new Intl.NumberFormat("es-UY", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

let sesion = null;

formulario.addEventListener("submit", async evento => {
    evento.preventDefault();
    entrar.disabled = true;
    mostrarError(errorIngreso, "");

    const campos = new FormData(formulario);
    try {
        const login = await pedirApi("/api/sesiones", {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ usuario: campos.get("usuario").trim(), contrasena: campos.get("contrasena") })
        });
        sesion = {
            token: login.token,
            cancelacion: new AbortController(),
            consultando: false,
            pendiente: false,
            socket: null,
            reconexion: null
        };

        formulario.reset();
        usuarioActivo.textContent = login.usuario;
        ingreso.hidden = true;
        cuenta.hidden = false;
        catalogo.hidden = false;
        mensajeCatalogo.textContent = "Cargando modelos…";
        actualizarCatalogo(sesion);
        conectarWebSocket(sesion);
        iniciarPagos(sesion, cerrarEnPantalla);
    } catch (error) {
        mostrarError(errorIngreso, mensajeError(error));
    } finally {
        entrar.disabled = false;
    }
});

salir.addEventListener("click", async () => {
    if (!sesion) return;
    const token = sesion.token;
    cerrarEnPantalla("");
    entrar.disabled = true;
    try {
        await pedirApi("/api/sesiones", { method: "DELETE", token });
    } catch (error) {
        if (error.estado !== 401) {
            mostrarError(errorIngreso, "Se cerró la sesión en esta pantalla. No se pudo avisar al servidor.");
        }
    } finally {
        entrar.disabled = false;
    }
});

function cerrarEnPantalla(mensaje) {
    const anterior = sesion;
    sesion = null;
    anterior?.cancelacion.abort();
    clearTimeout(anterior?.reconexion);
    anterior?.socket?.close();
    detenerPagos();
    modelos.replaceChildren();
    usuarioActivo.textContent = "";
    mensajeCatalogo.textContent = "";
    mostrarError(errorCatalogo, "");
    catalogo.hidden = true;
    cuenta.hidden = true;
    ingreso.hidden = false;
    mostrarError(errorIngreso, mensaje);
}

function conectarWebSocket(actual) {
    if (sesion !== actual) return;
    mostrarEstado("Conectando actualizaciones…");
    const url = new URL("/ws/catalogo", window.location.href);
    url.protocol = url.protocol === "https:" ? "wss:" : "ws:";
    const socket = new WebSocket(url);
    actual.socket = socket;

    socket.addEventListener("open", () => {
        if (sesion !== actual) return;
        mostrarEstado("En vivo", true);
        actualizarCatalogo(actual);
    });
    socket.addEventListener("message", () => {
        if (sesion !== actual) return;
        actualizarCatalogo(actual);
        // Una venta confirmada también cambia el estado de la reserva y del pago.
        actualizarPagos();
    });
    socket.addEventListener("close", () => {
        if (sesion !== actual) return;
        mostrarEstado("Reconectando…");
        actualizarCatalogo(actual);
        actual.reconexion = setTimeout(() => conectarWebSocket(actual), 2000);
    });
}

async function actualizarCatalogo(actual) {
    actual.pendiente = true;
    if (actual.consultando) return;
    actual.consultando = true;
    try {
        while (actual.pendiente && sesion === actual) {
            actual.pendiente = false;
            try {
                const datos = await pedirApi("/api/modelos", {
                    token: actual.token,
                    signal: actual.cancelacion.signal,
                    cache: "no-store"
                });
                if (sesion === actual) {
                    mostrarModelos(datos);
                    mostrarError(errorCatalogo, "");
                }
            } catch (error) {
                if (sesion !== actual) return;
                if (error.estado === 401) {
                    cerrarEnPantalla("La sesión venció. Volvé a iniciar sesión.");
                    return;
                }
                mostrarError(errorCatalogo, mensajeError(error));
            }
        }
    } finally {
        actual.consultando = false;
    }
}

function mostrarModelos(datos) {
    modelos.replaceChildren();
    for (const modelo of datos) {
        const fila = modelos.insertRow();
        fila.insertCell().textContent = modelo.nombre;
        const precio = fila.insertCell();
        precio.className = "numero";
        precio.textContent = "$ " + formatoPrecio.format(modelo.precio);
        const stock = fila.insertCell();
        stock.className = "numero";
        stock.textContent = modelo.unidadesDisponibles;
    }
    mensajeCatalogo.textContent = datos.length === 0 ? "Todavía no hay modelos en el catálogo." : "";
}

function mostrarError(elemento, mensaje) {
    elemento.textContent = mensaje;
    elemento.hidden = mensaje.length === 0;
}

function mostrarEstado(texto, enVivo = false) {
    estadoConexion.textContent = texto;
    estadoConexion.classList.toggle("en-vivo", enVivo);
}

function mensajeError(error) {
    return error instanceof ErrorApi ? error.message : "No se pudo conectar con el servidor. Intentá de nuevo.";
}
