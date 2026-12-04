#!/usr/bin/env bash
# The lab-in-a-box (lab/compose.yaml): up (start and wait until the Blackboard answers), down (stop, remove the volumes).
#   lab/lab.sh up            the images already on this machine (docker compose pull first to refresh the edge tags)
#   lab/lab.sh down
# Needs Docker with compose and curl. Exit code 0 once the semantic service is healthy and the real-time process has
# logged its start; the logs of the loader and the services otherwise.
set -euo pipefail
cd "$(dirname "$0")"

case "${1:-up}" in
  up)
    docker compose up -d
    # The semantic service depends on the loader having completed, so `up -d` returns once the loader has exited; its
    # exit code is read from the container itself.
    status="$(docker inspect -f '{{.State.ExitCode}}' "$(docker compose ps -aq vocabulary)")"
    docker compose logs --no-log-prefix vocabulary | tail -5
    [ "$status" -eq 0 ] || { echo "the vocabulary loader failed with $status"; docker compose logs fuseki | tail -40; exit 1; }
    echo "waiting for the semantic service and the real-time process"
    for i in $(seq 1 120); do
      if curl -sf http://127.0.0.1:8080/api/v1/health > /dev/null && docker compose logs --no-log-prefix realtime 2>&1 | grep "OPC UA server started" > /dev/null; then
        echo "lab up after ${i} s: opc.tcp://localhost:48030, http://localhost:8080/api/v1"
        exit 0
      fi
      sleep 1
    done
    echo "the lab did not come up in 120 s"
    docker compose ps
    docker compose logs --no-log-prefix --tail 40 semantic
    docker compose logs --no-log-prefix --tail 40 realtime
    exit 1
    ;;
  down)
    docker compose down -v
    ;;
  *)
    echo "usage: lab.sh [up|down]"
    exit 2
    ;;
esac
