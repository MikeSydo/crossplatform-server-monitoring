FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/Monitoring.Shared/Monitoring.Shared.csproj src/Monitoring.Shared/
COPY src/Monitoring.Agent/Monitoring.Agent.csproj src/Monitoring.Agent/
RUN dotnet restore src/Monitoring.Agent/Monitoring.Agent.csproj -r linux-x64

COPY src/Monitoring.Shared/ src/Monitoring.Shared/
COPY src/Monitoring.Agent/ src/Monitoring.Agent/
RUN dotnet publish src/Monitoring.Agent/Monitoring.Agent.csproj \
    -c Release -r linux-x64 --self-contained --no-restore -o /out

FROM ubuntu:24.04
RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl git libicu74 \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /out /opt/monitoring-agent
RUN useradd --system --home-dir /var/lib/monitoring-agent --shell /usr/sbin/nologin monitoring \
    && install -d -m 700 -o monitoring /var/lib/monitoring-agent

ENV Agent__StateDirectory=/var/lib/monitoring-agent
WORKDIR /opt/monitoring-agent
USER monitoring
CMD ["bash"]
