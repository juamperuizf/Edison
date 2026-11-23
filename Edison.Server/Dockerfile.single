FROM mcr.microsoft.com/dotnet/sdk:10.0

WORKDIR /src
COPY Edison.Network/Edison.Network.csproj Edison.Network/
COPY Edison.Server/Edison.Server.csproj Edison.Server/
RUN dotnet restore Edison.Server/Edison.Server.csproj

COPY . .
RUN dotnet publish Edison.Server/Edison.Server.csproj -c Release --no-restore -o /app

ENV ServerIp=0.0.0.0 \
    ServerPort=8000 \
    GrpcPort=8001 \
    HttpPort=8002 \
    TiempoReservaSegundos=10 \
    ImagesPath=/data/imagenes \
    ComprobantesPath=/data/comprobantes \
    TZ=America/Montevideo

EXPOSE 8000 8001 8002
ENTRYPOINT ["dotnet", "/app/Edison.Server.dll"]
