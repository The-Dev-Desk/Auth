# See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

# This stage is used when running from VS in fast mode (Default for Debug configuration)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
RUN apt-get update && apt-get upgrade -y --no-install-recommends && rm -rf /var/lib/apt/lists/*
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081


# This stage is used to build the service project
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["src/Identity.Api/Identity.Api.csproj", "src/Identity.Api/"]
COPY ["src/Identity.ServiceDefaults/Identity.ServiceDefaults.csproj", "src/Identity.ServiceDefaults/"]
COPY ["src/Identity.Contracts/Identity.Contracts.csproj", "src/Identity.Contracts/"]
COPY ["src/Identity.Domain/Identity.Domain.csproj", "src/Identity.Domain/"]
COPY ["src/Identity.Application/Identity.Application.csproj", "src/Identity.Application/"]
COPY ["src/Identity.Auth0/Identity.Auth0.csproj", "src/Identity.Auth0/"]
COPY ["src/Identity.Infrastructure/Identity.Infrastructure.csproj", "src/Identity.Infrastructure/"]
RUN dotnet restore "./src/Identity.Api/Identity.Api.csproj"
COPY src/Identity.Api/ src/Identity.Api/
COPY src/Identity.ServiceDefaults/ src/Identity.ServiceDefaults/
COPY src/Identity.Contracts/ src/Identity.Contracts/
COPY src/Identity.Domain/ src/Identity.Domain/
COPY src/Identity.Application/ src/Identity.Application/
COPY src/Identity.Auth0/ src/Identity.Auth0/
COPY src/Identity.Infrastructure/ src/Identity.Infrastructure/
WORKDIR "/src/src/Identity.Api"
RUN dotnet build "./Identity.Api.csproj" -c $BUILD_CONFIGURATION -o /app/build

# This stage is used to publish the service project to be copied to the final stage
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./Identity.Api.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

# This stage is used in production or when running from VS in regular mode (Default when not using the Debug configuration)
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Identity.Api.dll"]
