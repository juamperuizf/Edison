FROM mcr.microsoft.com/dotnet/sdk:10.0

WORKDIR /src
COPY Edison.Network/Edison.Network.csproj Edison.Network/
COPY Edison.Client/Edison.Client.csproj Edison.Client/
RUN dotnet restore Edison.Client/Edison.Client.csproj

COPY . .
RUN dotnet publish Edison.Client/Edison.Client.csproj -c Release --no-restore -o /app
RUN mkdir -p /data/descargas /data/subidas

ENV LocalIp=0.0.0.0 \
    LocalPort=0 \
    ServerIp=servidor \
    ServerPort=8000 \
    TZ=America/Montevideo

WORKDIR /data/descargas
ENTRYPOINT ["dotnet", "/app/Edison.Client.dll"]
