# syntax=docker/dockerfile:1
# Build context: repository root (see docker-compose.yml).

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Solution-wide build settings (analyzers, warnings-as-errors, generated-code rules) first.
COPY global.json Directory.Build.props .editorconfig ./

# Restore in its own layer so it is cached until a project file changes.
COPY src/AgentOrchestrator.Domain/AgentOrchestrator.Domain.csproj src/AgentOrchestrator.Domain/
COPY src/AgentOrchestrator.Application/AgentOrchestrator.Application.csproj src/AgentOrchestrator.Application/
COPY src/AgentOrchestrator.Infrastructure/AgentOrchestrator.Infrastructure.csproj src/AgentOrchestrator.Infrastructure/
COPY src/AgentOrchestrator.Api/AgentOrchestrator.Api.csproj src/AgentOrchestrator.Api/
RUN dotnet restore src/AgentOrchestrator.Api/AgentOrchestrator.Api.csproj

COPY src/ src/
RUN dotnet publish src/AgentOrchestrator.Api/AgentOrchestrator.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    ConnectionStrings__Orchestrator="Data Source=/app/data/orchestrator.db" \
    DOTNET_NOLOGO=1

# SQLite lives on a volume owned by the image's non-root user.
RUN mkdir -p /app/data && chown app:app /app/data
COPY --from=build --chown=app:app /app/publish .

USER app
EXPOSE 8080
VOLUME ["/app/data"]

# The runtime image has no curl/wget; bash's /dev/tcp is enough to probe /health.
HEALTHCHECK --interval=10s --timeout=3s --start-period=20s --retries=6 \
  CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080 && printf "GET /health HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n" >&3 && grep -q "Healthy" <&3'

ENTRYPOINT ["dotnet", "AgentOrchestrator.Api.dll"]
