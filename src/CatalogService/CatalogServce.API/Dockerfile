# デバッグ コンテナーをカスタマイズする方法と、Visual Studio がこの Dockerfile を使用してより高速なデバッグのためにイメージをビルドする方法については、https://aka.ms/customizecontainer をご覧ください。

# このステージは、VS から高速モードで実行するときに使用されます (デバッグ構成の既定値)
ARG BUILD_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/aspnet:10.0

FROM ${RUNTIME_IMAGE} AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081


# このステージは、サービス プロジェクトのビルドに使用されます
FROM ${BUILD_IMAGE} AS build
ARG BUILD_CONFIGURATION=Release
# 起動性能の比較時に ReadyToRun を有効にする。
ARG PUBLISH_READY_TO_RUN=false
WORKDIR /src
COPY ["Directory.Packages.props", "Directory.Build.props", "Directory.Build.targets", "global.json", "./"]
COPY ["src/Shared/MovieCollector.Shared/MovieCollector.Shared.csproj", "Shared/MovieCollector.Shared/"]
COPY ["src/Shared/MovieCollector.ServiceDefaults/MovieCollector.ServiceDefaults.csproj", "Shared/MovieCollector.ServiceDefaults/"]
COPY ["src/CatalogService/CatalogServce.API/CatalogServce.API.csproj", "CatalogService/CatalogServce.API/"]
COPY ["src/ImageProcessing/MovieRegistry.ImageJobs/MovieRegistry.ImageJobs.csproj", "ImageProcessing/MovieRegistry.ImageJobs/"]
RUN dotnet restore "./CatalogService/CatalogServce.API/CatalogServce.API.csproj" -p:Configuration="$BUILD_CONFIGURATION" -p:PublishReadyToRun="$PUBLISH_READY_TO_RUN"
COPY ["src/Shared/MovieCollector.Shared/", "Shared/MovieCollector.Shared/"]
COPY ["src/Shared/MovieCollector.ServiceDefaults/", "Shared/MovieCollector.ServiceDefaults/"]
COPY ["src/CatalogService/CatalogServce.API/", "CatalogService/CatalogServce.API/"]
COPY ["src/ImageProcessing/MovieRegistry.ImageJobs/", "ImageProcessing/MovieRegistry.ImageJobs/"]
WORKDIR "/src/CatalogService/CatalogServce.API"

# このステージは、最終ステージにコピーするサービス プロジェクトを公開するために使用されます
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./CatalogServce.API.csproj" -c "$BUILD_CONFIGURATION" --no-restore -o /app/publish /p:UseAppHost=false /p:PublishReadyToRun="$PUBLISH_READY_TO_RUN"

# このステージは、運用環境または VS から通常モードで実行している場合に使用されます (デバッグ構成を使用しない場合の既定)
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "CatalogServce.API.dll"]
