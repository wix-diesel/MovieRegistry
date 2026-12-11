# デバッグ コンテナーをカスタマイズする方法と、Visual Studio がこの Dockerfile を使用してより高速なデバッグのためにイメージをビルドする方法については、https://aka.ms/customizecontainer をご覧ください。

# このステージは、VS から高速モードで実行するときに使用されます (デバッグ構成の既定値)
ARG BUILD_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/aspnet:10.0

FROM ${RUNTIME_IMAGE} AS base
ARG CORS_ALLOWED_ORIGINS_0=http://localhost:8082
ARG CORS_ALLOWED_ORIGINS_1=http://localhost:3000
ARG CORS_ALLOWED_ORIGINS_2=https://localhost:3000
ENV Cors__AllowedOrigins__0=$CORS_ALLOWED_ORIGINS_0
ENV Cors__AllowedOrigins__1=$CORS_ALLOWED_ORIGINS_1
ENV Cors__AllowedOrigins__2=$CORS_ALLOWED_ORIGINS_2
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081


# このステージは、サービス プロジェクトのビルドに使用されます
FROM ${BUILD_IMAGE} AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Directory.Packages.props", "Directory.Build.props", "Directory.Build.targets", "global.json", "./"]
COPY ["src/Shared/MovieCollector.ServiceDefaults/MovieCollector.ServiceDefaults.csproj", "Shared/MovieCollector.ServiceDefaults/"]
COPY ["src/Shared/MovieCollector.Shared/MovieCollector.Shared.csproj", "Shared/MovieCollector.Shared/"]
COPY ["src/ImportService/MovieRegister.Core/MovieRegister.Core.csproj", "ImportService/MovieRegister.Core/"]
COPY ["src/ImportService/MovieRegistry.Import.API/MovieRegistry.Import.API.csproj", "ImportService/MovieRegistry.Import.API/"]
RUN dotnet restore "./ImportService/MovieRegistry.Import.API/MovieRegistry.Import.API.csproj" -p:Configuration="$BUILD_CONFIGURATION"
COPY ["src/Shared/MovieCollector.Shared/", "Shared/MovieCollector.Shared/"]
COPY ["src/Shared/MovieCollector.ServiceDefaults/", "Shared/MovieCollector.ServiceDefaults/"]
COPY ["src/ImportService/MovieRegister.Core/", "ImportService/MovieRegister.Core/"]
COPY ["src/ImportService/MovieRegistry.Import.API/", "ImportService/MovieRegistry.Import.API/"]
WORKDIR "/src/ImportService/MovieRegistry.Import.API"

# このステージは、最終ステージにコピーするサービス プロジェクトを公開するために使用されます
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./MovieRegistry.Import.API.csproj" -c "$BUILD_CONFIGURATION" --no-restore -o /app/publish /p:UseAppHost=false

# このステージは、運用環境または VS から通常モードで実行している場合に使用されます (デバッグ構成を使用しない場合の既定)
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "MovieRegistry.Import.API.dll"]
