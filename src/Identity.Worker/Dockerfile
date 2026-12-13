FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["src/Identity.Contracts/Identity.Contracts.csproj", "src/Identity.Contracts/"]
COPY ["src/Identity.Domain/Identity.Domain.csproj", "src/Identity.Domain/"]
COPY ["src/Identity.Application/Identity.Application.csproj", "src/Identity.Application/"]
COPY ["src/Identity.Auth0/Identity.Auth0.csproj", "src/Identity.Auth0/"]
COPY ["src/Identity.Infrastructure/Identity.Infrastructure.csproj", "src/Identity.Infrastructure/"]
COPY ["src/Identity.Worker/Identity.Worker.csproj", "src/Identity.Worker/"]
RUN dotnet restore "src/Identity.Worker/Identity.Worker.csproj"
COPY src/Identity.Contracts/ src/Identity.Contracts/
COPY src/Identity.Domain/ src/Identity.Domain/
COPY src/Identity.Application/ src/Identity.Application/
COPY src/Identity.Auth0/ src/Identity.Auth0/
COPY src/Identity.Infrastructure/ src/Identity.Infrastructure/
COPY src/Identity.Worker/ src/Identity.Worker/
RUN dotnet publish "src/Identity.Worker/Identity.Worker.csproj" -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
RUN apt-get update && apt-get upgrade -y --no-install-recommends && rm -rf /var/lib/apt/lists/*
USER $APP_UID
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Identity.Worker.dll"]
