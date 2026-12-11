# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["Directory.Packages.props", "Directory.Build.props", "Directory.Build.targets", "global.json", "./"]
COPY ["src/ImageProcessing/MovieRegistry.ImageJobs/", "ImageProcessing/MovieRegistry.ImageJobs/"]
COPY ["src/ImageProcessing/MovieRegistry.ImageProcessing/", "ImageProcessing/MovieRegistry.ImageProcessing/"]
COPY ["src/ImageProcessing/MovieRegistry.ImageConversion.Worker/", "ImageProcessing/MovieRegistry.ImageConversion.Worker/"]
RUN --mount=type=secret,id=proxy_ca \
    if [ -f /run/secrets/proxy_ca ]; then cp /run/secrets/proxy_ca /usr/local/share/ca-certificates/build-proxy.crt && update-ca-certificates; fi; \
    dotnet publish ImageProcessing/MovieRegistry.ImageConversion.Worker/MovieRegistry.ImageConversion.Worker.csproj -c Release -o /out

FROM mcr.microsoft.com/azure-functions/dotnet-isolated:4-dotnet-isolated10.0
ENV AzureWebJobsScriptRoot=/home/site/wwwroot \
    AzureFunctionsJobHost__Logging__Console__IsEnabled=true
COPY --from=build /out /home/site/wwwroot
RUN chown -R 1000:1000 /home/site/wwwroot
USER 1000:1000
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
