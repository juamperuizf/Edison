# Multi-stage build: la imagen se arma en dos etapas y solo la última queda como imagen final.
# Dockerfile.single conserva la versión anterior, de una sola etapa, para poder comparar tamaños
# (ver DOCKER.md, "Multi-stage build del servidor principal").

# Etapa 1 (build): imagen SDK, con el compilador, NuGet y las herramientas de Protobuf. Pesa
# varias veces más que el runtime y nada de eso hace falta para ejecutar el servidor.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src

# Primero solo los .csproj: mientras no cambien las dependencias, Docker reutiliza la capa del
# restore y no vuelve a descargar los paquetes en cada build.
COPY Edison.Network/Edison.Network.csproj Edison.Network/
COPY Edison.Server/Edison.Server.csproj Edison.Server/
RUN dotnet restore Edison.Server/Edison.Server.csproj

COPY Edison.Network/ Edison.Network/
COPY Edison.Server/ Edison.Server/
RUN dotnet publish Edison.Server/Edison.Server.csproj -c Release --no-restore -o /app

# Etapa 2 (final): solo el runtime de ASP.NET y los archivos publicados. El código fuente, el SDK
# y la caché de NuGet quedan en la etapa anterior y no llegan a esta imagen.
FROM mcr.microsoft.com/dotnet/aspnet:10.0

WORKDIR /app
COPY --from=build /app .

# La imagen base define ASPNETCORE_HTTP_PORTS=8080. Se vacía porque los puertos los fijan
# GrpcPort y HttpPort.
ENV ASPNETCORE_HTTP_PORTS= \
    ServerIp=0.0.0.0 \
    ServerPort=8000 \
    GrpcPort=8001 \
    HttpPort=8002 \
    TiempoReservaSegundos=10 \
    ImagesPath=/data/imagenes \
    ComprobantesPath=/data/comprobantes \
    TZ=America/Montevideo

EXPOSE 8000 8001 8002
ENTRYPOINT ["dotnet", "Edison.Server.dll"]
