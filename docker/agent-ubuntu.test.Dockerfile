# Test image: the agent as a self-contained linux-x64 publish on Ubuntu 24.04, running as a
# dedicated non-root user with its state in /var/lib/monitoring-agent (ARCHITECTURE.md section 7).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Monitoring.Shared/Monitoring.Shared.csproj src/Monitoring.Shared/
COPY src/Monitoring.Agent/Monitoring.Agent.csproj src/Monitoring.Agent/
RUN dotnet restore src/Monitoring.Agent/Monitoring.Agent.csproj -r linux-x64
COPY src/Monitoring.Shared/ src/Monitoring.Shared/
COPY src/Monitoring.Agent/ src/Monitoring.Agent/
RUN dotnet publish src/Monitoring.Agent/Monitoring.Agent.csproj -c Release -r linux-x64 --self-contained --no-restore -o /out

FROM ubuntu:24.04
RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl jq libicu74 \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build /out /opt/monitoring-agent
COPY docker/agent-test-entrypoint.sh /usr/local/bin/agent-test-entrypoint.sh
# The script may arrive with CRLF line endings from a Windows checkout.
RUN sed -i 's/\r$//' /usr/local/bin/agent-test-entrypoint.sh \
    && chmod 755 /usr/local/bin/agent-test-entrypoint.sh \
    && useradd --system --home-dir /var/lib/monitoring-agent --shell /usr/sbin/nologin monitoring \
    && install -d -m 700 -o monitoring /var/lib/monitoring-agent
USER monitoring
ENTRYPOINT ["/usr/local/bin/agent-test-entrypoint.sh"]
