FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY ["src/Api/CentralVpnController.Api.csproj", "src/Api/"]
COPY ["src/Application/CentralVpnController.Application.csproj", "src/Application/"]
COPY ["src/Domain/CentralVpnController.Domain.csproj", "src/Domain/"]
COPY ["src/Infrastructure/CentralVpnController.Infrastructure.csproj", "src/Infrastructure/"]
RUN dotnet restore "src/Api/CentralVpnController.Api.csproj"

COPY . .
RUN dotnet publish "src/Api/CentralVpnController.Api.csproj" -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_HTTP_PORTS=8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "CentralVpnController.Api.dll"]
