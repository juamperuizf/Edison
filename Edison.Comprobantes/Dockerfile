FROM mcr.microsoft.com/dotnet/sdk:10.0

WORKDIR /src
COPY Edison.Network/Edison.Network.csproj Edison.Network/
COPY Edison.Comprobantes/Edison.Comprobantes.csproj Edison.Comprobantes/
RUN dotnet restore Edison.Comprobantes/Edison.Comprobantes.csproj

COPY . .
RUN dotnet publish Edison.Comprobantes/Edison.Comprobantes.csproj -c Release --no-restore -o /app

ENTRYPOINT ["dotnet", "/app/Edison.Comprobantes.dll"]
