ARG BUILD_IMAGE=mcr.microsoft.com/dotnet/sdk:11.0
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/aspnet:11.0

FROM ${RUNTIME_IMAGE} AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM ${BUILD_IMAGE} AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Directory.Packages.props", "Directory.Build.props", "Directory.Build.targets", "global.json", "./"]
COPY ["src/Shared/MovieCollector.Shared/MovieCollector.Shared.csproj", "Shared/MovieCollector.Shared/"]
COPY ["src/Shared/MovieCollector.ServiceDefaults/MovieCollector.ServiceDefaults.csproj", "Shared/MovieCollector.ServiceDefaults/"]
COPY ["src/UserManager/UserManager.API/UserManager.API.csproj", "UserManager/UserManager.API/"]
COPY ["src/UserManager/UserManager.Cosmos/UserManager.Cosmos.csproj", "UserManager/UserManager.Cosmos/"]
RUN dotnet restore "./UserManager/UserManager.API/UserManager.API.csproj" -p:Configuration="$BUILD_CONFIGURATION"
COPY ["src/Shared/MovieCollector.Shared/", "Shared/MovieCollector.Shared/"]
COPY ["src/Shared/MovieCollector.ServiceDefaults/", "Shared/MovieCollector.ServiceDefaults/"]
COPY ["src/UserManager/UserManager.API/", "UserManager/UserManager.API/"]
COPY ["src/UserManager/UserManager.Cosmos/", "UserManager/UserManager.Cosmos/"]
WORKDIR "/src/UserManager/UserManager.API"

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./UserManager.API.csproj" -c "$BUILD_CONFIGURATION" --no-restore -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "UserManager.API.dll"]
