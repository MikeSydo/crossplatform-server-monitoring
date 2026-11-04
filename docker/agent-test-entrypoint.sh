#!/bin/sh
# Test entrypoint: on the first start the agent creates its host through the open development
# endpoint (GOAL.md decision A9) and enrolls with the one-time code, which is never printed.
# Later starts reuse the stored credential.
set -eu

agent=/opt/monitoring-agent/Monitoring.Agent
state=/var/lib/monitoring-agent
server="${AGENT_SERVER:?Set AGENT_SERVER}"

if [ ! -f "$state/credential.json" ]; then
    # The backend answers 401 on the ingest route once it is up.
    until [ "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$server/api/agent/batches")" = "401" ]; do
        echo "Waiting for the backend at $server ..."
        sleep 2
    done

    code=$(curl -fsS -X POST "$server/api/hosts" \
        -H 'Content-Type: application/json' \
        -d "{\"displayName\":\"${AGENT_DISPLAY_NAME:-test-agent}\"}" | jq -r .enrollmentCode)
    "$agent" enroll --server "$server" --code "$code"
    unset code
fi

exec "$agent" run
