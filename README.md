# EDISON

EDISON is a client-server platform for reserving electric vehicles. The TCP console client handles vehicle listings and reservations. The web interface shows live availability and lets users simulate payment for a confirmed reservation. Successful payments become sales, generate receipts, and appear in the administrative console's live statistics.

Team project for **Network Programming** at **Universidad ORT Uruguay** (2026).

## Features

- Vehicle listings with stock, prices, and images transferred in chunks over a custom TCP protocol.
- Reservations with deferred confirmation, cancellation, and the agreed price recorded at booking.
- Live web catalog and a JWT-authenticated REST API for simulated payments.
- Automatic sales receipts and live commercial statistics driven by RabbitMQ events and WebSocket updates.
- Persistent storage in MySQL and a local environment managed with Docker Compose.

## Architecture

The services use **C# and .NET 10**. The payment and statistics APIs use **ASP.NET Core**. The browser client uses HTML, CSS, and JavaScript.

```mermaid
flowchart LR
    Client[TCP console client] -->|Custom TCP protocol| Server[Main server]
    Browser[Web catalog] <-->|REST and WebSockets| Payments[Payment service]
    Payments -->|gRPC validation and payment webhook| Server
    Server -->|Publishes events| Broker[RabbitMQ]
    Broker --> Payments
    Broker --> Receipts[Receipt worker]
    Broker --> Stats[Statistics service]
    Admin[Admin console] <-->|REST and WebSockets| Stats
    Server --> Database[(MySQL)]
    Payments --> Database
    Stats --> Database
```

The payment service validates reservations through gRPC and notifies the main server through a webhook when a payment is approved. The main server records the sale and publishes an event. The receipt worker and statistics service process that event independently.

## Run locally

You need **Docker with Docker Compose**. From the repository root, copy the example configuration to `.env` and set the values for your local environment.

```bash
cp .env.example .env
docker compose up -d --build servidor pagos comprobantes estadisticas
```

Start the TCP client in a second terminal.

```bash
docker compose --profile cliente run --build --rm cliente
```

Register a user and create a vehicle listing and a reservation in the console. Then open the [web catalog](http://localhost:8100), sign in, and simulate payment once the reservation is confirmed.

Start the admin console to view sales statistics.

```bash
docker compose --profile admin run --build --rm admin
```

The [Docker guide](DOCKER.md) covers configuration, sample data, and how to run multiple receipt workers.

## API testing

Import the Postman collections for [payments](Documentacion/Postman/EDISON-Pagos.postman_collection.json) and [sales statistics](Documentacion/Postman/EDISON-Estadisticas.postman_collection.json) to try the REST APIs.

## Documentation and releases

The [v3.0.0 release](https://github.com/juamperuizf/Edison/releases/tag/v3.0.0) includes the technical report and a demo archive. The report covers the architecture, reservation-to-sale workflow, Docker setup, and test plan. Reports for all three milestones are in [`Documentacion/`](Documentacion/).

## Team

- Agustín García
- Juan Ruiz ([juamperuizf](https://github.com/juamperuizf))
