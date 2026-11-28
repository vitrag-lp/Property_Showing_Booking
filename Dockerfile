# syntax=docker/dockerfile:1.7

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/PropertyShowingBooking.Domain/PropertyShowingBooking.Domain.csproj src/PropertyShowingBooking.Domain/
COPY src/PropertyShowingBooking.Application/PropertyShowingBooking.Application.csproj src/PropertyShowingBooking.Application/
COPY src/PropertyShowingBooking.Infrastructure/PropertyShowingBooking.Infrastructure.csproj src/PropertyShowingBooking.Infrastructure/
COPY src/PropertyShowingBooking.Api/PropertyShowingBooking.Api.csproj src/PropertyShowingBooking.Api/

RUN dotnet restore src/PropertyShowingBooking.Api/PropertyShowingBooking.Api.csproj

COPY src/ src/

RUN dotnet publish src/PropertyShowingBooking.Api/PropertyShowingBooking.Api.csproj \
    -c Release \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_gcServer=1 \
    HOME=/home/app \
    TZ=UTC

RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /home/app/.aspnet/DataProtection-Keys \
    && chown -R app:app /home/app

COPY --from=build --chown=app:app /app/publish ./

USER app
EXPOSE 8080

HEALTHCHECK --interval=15s --timeout=3s --start-period=25s --retries=5 \
    CMD curl -fsS http://127.0.0.1:8080/health/ready || exit 1

ENTRYPOINT ["dotnet", "PropertyShowingBooking.Api.dll"]
