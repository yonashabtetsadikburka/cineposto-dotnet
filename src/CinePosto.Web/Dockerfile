# syntax=docker/dockerfile:1
# Build context: the repository root. Build with: docker build -f src/CinePosto.Web/Dockerfile .

# The SDK version matches global.json, so the image builds with the same SDK as CI and local development.
ARG DOTNET_SDK_VERSION=10.0.300
ARG DOTNET_RUNTIME_VERSION=10.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_SDK_VERSION} AS build
WORKDIR /src

# Restore first, from the project and lock files only, so this layer is cached until a dependency changes. Locked
# mode: the packages must match packages.lock.json, version and hash. The web app has no project reference: it reads
# the catalog through the Api.
COPY global.json Directory.Build.props .editorconfig ./
COPY src/CinePosto.Web/CinePosto.Web.csproj src/CinePosto.Web/packages.lock.json src/CinePosto.Web/
RUN dotnet restore src/CinePosto.Web/CinePosto.Web.csproj --locked-mode

COPY src/CinePosto.Web/ src/CinePosto.Web/
RUN dotnet publish src/CinePosto.Web/CinePosto.Web.csproj \
    --configuration Release --no-restore --output /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_RUNTIME_VERSION} AS final
WORKDIR /app

# The pages are drawn here; CINEPOSTO_API_BASE_URL (the address of the Api) is given when the container starts, and
# the app refuses to start without it. Nothing is stored: the container can run with a read-only file system.
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

COPY --from=build /app/publish ./

# The static files and the texts of the pages. The build context excludes web/tests (see .dockerignore).
COPY web/ ./wwwroot/

USER $APP_UID
ENTRYPOINT ["dotnet", "CinePosto.Web.dll"]
