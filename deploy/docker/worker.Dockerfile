# syntax=docker/dockerfile:1.7
# BP Bastion Worker (MassTransit consumers, Quartz jobs, report saga, ML.NET). Build context: repository root.
#   docker build -f deploy/docker/worker.Dockerfile -t bpbastion/worker:local .

FROM mcr.microsoft.com/dotnet/sdk:10.0.400-noble AS build
ARG TARGETARCH
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/BpBastion.Domain/BpBastion.Domain.csproj src/BpBastion.Domain/
COPY src/BpBastion.Contracts/BpBastion.Contracts.csproj src/BpBastion.Contracts/
COPY src/BpBastion.Application/BpBastion.Application.csproj src/BpBastion.Application/
COPY src/BpBastion.Infrastructure/BpBastion.Infrastructure.csproj src/BpBastion.Infrastructure/
COPY src/BpBastion.Worker/BpBastion.Worker.csproj src/BpBastion.Worker/
# Restore for the image's own architecture only: this drops the other platforms' native libraries (ML.NET, QuestPDF).
RUN RID=$([ "$TARGETARCH" = arm64 ] && echo linux-arm64 || echo linux-x64) && echo "$RID" > /rid \
    && dotnet restore src/BpBastion.Worker/BpBastion.Worker.csproj -r "$RID"

COPY src/ src/
COPY db/migrations-sql/ db/migrations-sql/
RUN dotnet publish src/BpBastion.Worker/BpBastion.Worker.csproj -c Release --no-restore -r "$(cat /rid)" --no-self-contained -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble AS runtime
WORKDIR /app

# Native dependencies: QuestPDF (fontconfig) and ML.NET (OpenMP). Nothing else is added to the runtime image.
RUN apt-get update \
    && apt-get install -y --no-install-recommends libfontconfig1 libgomp1 \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /var/lib/bpbastion/reports \
    && chown -R app:app /var/lib/bpbastion

COPY --from=build --chown=app:app /out ./

ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0

USER app

# The Worker listens on 127.0.0.1:5205 (appsettings "Urls"), reachable only from inside the container.
HEALTHCHECK --interval=15s --timeout=5s --start-period=60s --retries=5 \
    CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/5205 && printf 'GET /health/ready HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && head -n1 <&3 | grep -q ' 200 '"]

ENTRYPOINT ["dotnet", "BpBastion.Worker.dll"]
