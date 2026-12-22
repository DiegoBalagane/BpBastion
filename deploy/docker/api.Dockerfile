# syntax=docker/dockerfile:1.7
# BP Bastion Api. Build context: repository root.
#   docker build -f deploy/docker/api.Dockerfile -t bpbastion/api:local .

FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble AS build
ARG TARGETARCH
WORKDIR /src

# Restore first, from project files only, so this layer is cached until a package changes.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/BpBastion.Domain/BpBastion.Domain.csproj src/BpBastion.Domain/
COPY src/BpBastion.Contracts/BpBastion.Contracts.csproj src/BpBastion.Contracts/
COPY src/BpBastion.Application/BpBastion.Application.csproj src/BpBastion.Application/
COPY src/BpBastion.Infrastructure/BpBastion.Infrastructure.csproj src/BpBastion.Infrastructure/
COPY src/BpBastion.Api/BpBastion.Api.csproj src/BpBastion.Api/
COPY tools/BpBastion.SeedGenerator/BpBastion.SeedGenerator.csproj tools/BpBastion.SeedGenerator/
# Restore for the image's own architecture only: this drops the other platforms' native libraries (ML.NET, QuestPDF).
RUN RID=$([ "$TARGETARCH" = arm64 ] && echo linux-arm64 || echo linux-x64) && echo "$RID" > /rid \
    && dotnet restore src/BpBastion.Api/BpBastion.Api.csproj -r "$RID"

COPY src/ src/
COPY tools/BpBastion.SeedGenerator/ tools/BpBastion.SeedGenerator/
COPY db/migrations-sql/ db/migrations-sql/
RUN dotnet publish src/BpBastion.Api/BpBastion.Api.csproj -c Release --no-restore -r "$(cat /rid)" --no-self-contained -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble AS runtime
WORKDIR /app

# Report PDFs live on a named volume shared with the Worker. Creating the folder here, owned by the
# runtime user, makes Docker initialise a new volume with the right owner.
RUN mkdir -p /var/lib/bpbastion/reports && chown -R app:app /var/lib/bpbastion

COPY --from=build --chown=app:app /out ./

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0

USER app
EXPOSE 8080

# Readiness covers SQL Server and RabbitMQ. The Api image has no curl: bash opens the socket itself.
HEALTHCHECK --interval=15s --timeout=5s --start-period=60s --retries=5 \
    CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health/ready HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && head -n1 <&3 | grep -q ' 200 '"]

ENTRYPOINT ["dotnet", "BpBastion.Api.dll"]
