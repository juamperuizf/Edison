FROM mcr.microsoft.com/dotnet/sdk:10.0

WORKDIR /src
COPY Edison.Network/Edison.Network.csproj Edison.Network/
COPY Edison.Admin/Edison.Admin.csproj Edison.Admin/
RUN dotnet restore Edison.Admin/Edison.Admin.csproj

COPY . .
RUN dotnet publish Edison.Admin/Edison.Admin.csproj -c Release --no-restore -o /app

ENTRYPOINT ["dotnet", "/app/Edison.Admin.dll"]
