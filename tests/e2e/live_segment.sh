#!/usr/bin/env bash
# One segment of the live run on a Linux runner (decision A41).
#
# Starts the database and the backend (docker-compose.test.yml, Development), enrolls two native agents
# on this host (raw = baseline level 2, swing = the proposed pipeline), runs tests/e2e/load_profile.py for
# MINUTES as the timer, stops the agents gracefully, and exports what the backend stored for each agent:
# batches (payload_bytes), per-batch series counters, samples, and the agent's own 1 Hz trace.
#
# Environment: SEGMENT, PROFILE (idle or load), MINUTES, OUT_DIR, and optionally SEED, FLUSH, EPS_CPU,
# EPS_MEM, EPS_DISK, EPS_NET, DOWNLOAD_URL, UPLOAD_URL. Run from the repository root after a Release build.
set -euo pipefail

: "${SEGMENT:?}" "${PROFILE:?}" "${MINUTES:?}" "${OUT_DIR:?}"
SEED=${SEED:-42}
FLUSH=${FLUSH:-30}
BACKEND=http://127.0.0.1:5103
WORK=${RUNNER_TEMP:-/tmp}/live
AGENT_DLL=$(pwd)/src/Monitoring.Agent/bin/Release/net10.0/Monitoring.Agent.dll
mkdir -p "$OUT_DIR" "$WORK"

# Throwaway credentials in their own env file, so a .env of the checkout is never read or written.
password=$(openssl rand -hex 24)
echo "::add-mask::$password"
printf 'POSTGRES_DB=monitoring\nPOSTGRES_USER=monitoring\nPOSTGRES_PASSWORD=%s\n' "$password" > "$WORK/live.env"
COMPOSE="docker compose --env-file $WORK/live.env -f docker-compose.yml -f docker-compose.dev.yml -f docker-compose.test.yml"

$COMPOSE up --build -d db backend
for _ in $(seq 1 120); do
  [ "$(curl -s -o /dev/null -w '%{http_code}' -X POST $BACKEND/api/agent/batches)" = "401" ] && break
  sleep 2
done

declare -A pids
for variant in raw swing; do
  state="$WORK/agent-$variant"
  host="live-linux-s$SEGMENT-$variant"
  code=$(curl -sf -X POST $BACKEND/api/hosts -H 'Content-Type: application/json' \
    -d "{\"displayName\":\"$host\"}" | python3 -c 'import json,sys; print(json.load(sys.stdin)["enrollmentCode"])')
  echo "::add-mask::$code"
  Agent__StateDirectory="$state" dotnet "$AGENT_DLL" enroll --server $BACKEND --code "$code"
  unset code
  Agent__StateDirectory="$state" Agent__TraceDirectory="$state/traces" Agent__Filter="$variant" \
    Agent__FlushSeconds="$FLUSH" Agent__Outbox=memory \
    Agent__Epsilon__Cpu="${EPS_CPU:-1}" Agent__Epsilon__Mem="${EPS_MEM:-1}" \
    Agent__Epsilon__Disk="${EPS_DISK:-1}" Agent__Epsilon__Net="${EPS_NET:-50000}" \
    nohup dotnet "$AGENT_DLL" run > "$OUT_DIR/agent-$variant.log" 2>&1 &
  pids[$variant]=$!
done

python3 tests/e2e/load_profile.py --profile "$PROFILE" --minutes "$MINUTES" --seed $((SEED + SEGMENT)) \
  --activities "$OUT_DIR/activities.csv" ${DOWNLOAD_URL:+--download-url "$DOWNLOAD_URL"} ${UPLOAD_URL:+--upload-url "$UPLOAD_URL"} \
  | tee "$OUT_DIR/load.log"

# SIGTERM lets each agent close its open segments, seal the final batch, and drain the outbox.
for variant in raw swing; do kill -TERM "${pids[$variant]}"; done
for variant in raw swing; do wait "${pids[$variant]}" || true; done

status=0
for variant in raw swing; do
  host="live-linux-s$SEGMENT-$variant"
  cp "$(ls -t "$WORK/agent-$variant/traces/"*.csv | head -1)" "$OUT_DIR/$variant-trace.csv"
  for query in agent_samples agent_epsilons live_batches live_batch_series; do
    name=${query#agent_}
    $COMPOSE exec -T db sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" --csv -v host='"$host"' -f -' \
      < "tests/e2e/$query.sql" > "$OUT_DIR/$variant-${name#live_}.csv"
  done
  python3 tests/e2e/compare_agent_trace.py "$OUT_DIR/$variant-trace.csv" "$OUT_DIR/$variant-samples.csv" \
    "$OUT_DIR/$variant-epsilons.csv" --min-covered $(( ${MINUTES%.*} * 30 )) | tee "$OUT_DIR/$variant-compare.txt" || status=1
done

$COMPOSE logs --no-color > "$OUT_DIR/compose.log" 2>&1
if grep -q "mst_" "$OUT_DIR"/*.log; then echo "An agent token appears in the logs."; status=1; fi
printf 'os,segment,profile,minutes,flush\nlinux,%s,%s,%s,%s\n' "$SEGMENT" "$PROFILE" "$MINUTES" "$FLUSH" > "$OUT_DIR/segment.csv"
$COMPOSE down -v
exit $status
