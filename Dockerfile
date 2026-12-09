# syntax=docker/dockerfile:1

# ---- Build: publish the Blazor WebAssembly app to static files ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

# Restore first so the layer is cached until the project file changes.
COPY global.json ./
COPY src/CountdownWidget/CountdownWidget.csproj src/CountdownWidget/
RUN dotnet restore src/CountdownWidget/CountdownWidget.csproj

COPY src/CountdownWidget/ src/CountdownWidget/
RUN dotnet publish src/CountdownWidget/CountdownWidget.csproj -c Release --no-restore -o /out

# ---- Runtime: nginx (non-root, port 8080) serving the static files ----
FROM nginxinc/nginx-unprivileged:alpine AS final
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /out/wwwroot/ /usr/share/nginx/html/

EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
  CMD wget -q --spider http://127.0.0.1:8080/ || exit 1
