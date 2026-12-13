FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY ["Auth.Contracts/Auth.Contracts.csproj", "Auth.Contracts/"]
COPY ["Auth.Domain/Auth.Domain.csproj", "Auth.Domain/"]
COPY ["Auth.Application/Auth.Application.csproj", "Auth.Application/"]
COPY ["Auth.Auth0/Auth.Auth0.csproj", "Auth.Auth0/"]
COPY ["Auth.Infrastructure/Auth.Infrastructure.csproj", "Auth.Infrastructure/"]
COPY ["Auth.Worker/Auth.Worker.csproj", "Auth.Worker/"]
RUN dotnet restore "Auth.Worker/Auth.Worker.csproj"
COPY Auth.Contracts/ Auth.Contracts/
COPY Auth.Domain/ Auth.Domain/
COPY Auth.Application/ Auth.Application/
COPY Auth.Auth0/ Auth.Auth0/
COPY Auth.Infrastructure/ Auth.Infrastructure/
COPY Auth.Worker/ Auth.Worker/
RUN dotnet publish "Auth.Worker/Auth.Worker.csproj" -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
RUN apt-get update && apt-get upgrade -y --no-install-recommends && rm -rf /var/lib/apt/lists/*
USER $APP_UID
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Auth.Worker.dll"]
