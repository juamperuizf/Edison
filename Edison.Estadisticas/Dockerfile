FROM mcr.microsoft.com/dotnet/sdk:10.0

WORKDIR /src
COPY Edison.Network/Edison.Network.csproj Edison.Network/
COPY Edison.Estadisticas/Edison.Estadisticas.csproj Edison.Estadisticas/
RUN dotnet restore Edison.Estadisticas/Edison.Estadisticas.csproj

COPY . .
RUN dotnet publish Edison.Estadisticas/Edison.Estadisticas.csproj -c Release --no-restore -o /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "/app/Edison.Estadisticas.dll"]
