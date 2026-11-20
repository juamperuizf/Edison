# Etapa 1: compila con la imagen SDK (tiene el compilador y las herramientas de Protobuf).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src
COPY Edison.Network/Edison.Network.csproj Edison.Network/
COPY Edison.Pagos/Edison.Pagos.csproj Edison.Pagos/
RUN dotnet restore Edison.Pagos/Edison.Pagos.csproj

COPY Edison.Network/ Edison.Network/
COPY Edison.Pagos/ Edison.Pagos/
RUN dotnet publish Edison.Pagos/Edison.Pagos.csproj -c Release --no-restore -o /app

# Etapa 2: la imagen final solo lleva el runtime de ASP.NET y los archivos publicados.
FROM mcr.microsoft.com/dotnet/aspnet:10.0

WORKDIR /app
COPY --from=build /app .

# La imagen base define ASPNETCORE_HTTP_PORTS=8080. Se vacía porque el puerto lo fija HttpPort.
ENV ASPNETCORE_HTTP_PORTS= \
    HttpPort=8100 \
    EdisonGrpcUrl=http://servidor:8001 \
    TZ=America/Montevideo

EXPOSE 8100
ENTRYPOINT ["dotnet", "Edison.Pagos.dll"]
