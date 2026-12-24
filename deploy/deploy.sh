#!/usr/bin/env bash
# Botni GitHub'da yig'ilgan image'ga yangilaydi. Serverda hech narsa yig'ilmaydi, .env va bazaga tegilmaydi.
#
# GitHub Actions buni SSH orqali chaqiradi: commit SSH_ORIGINAL_COMMAND'da, ghcr.io tokeni stdin'da keladi.
# Its output lands in the public Actions log, so container logs are never printed here.
set -euo pipefail

repository=ghcr.io/egamberdiyev03/ticket-radar
settle_seconds=${SETTLE_SECONDS:-30}

fail() { echo "XATO: $*" >&2; exit 1; }

docker_command=(docker)
run_docker() { "${docker_command[@]}" "$@"; }

compose() { run_docker compose -f compose.server.yaml "$@"; }

start() {
  # sudo drops the environment, so the image is passed through a file.
  printf 'BOT_IMAGE=%s\n' "$1" > .env.deploy
  compose --env-file .env --env-file .env.deploy up -d --no-build
}

bot_state() { run_docker inspect -f '{{.State.Running}} {{.RestartCount}}' "$(compose_bot)"; }

# Running, and Docker had no crash to restart it from while we watched.
settled() {
  local before
  before=$(bot_state)
  sleep "$settle_seconds"
  [[ $before = true* ]] && [ "$(bot_state)" = "$before" ]
}

compose_bot() { run_docker ps -aq --filter label=com.docker.compose.project=ticket-radar --filter label=com.docker.compose.service=bot | head -n 1; }

main() {
  local commit=${SSH_ORIGINAL_COMMAND:-${1:-}} token="" image previous="" container registry_config old

  [[ $commit =~ ^[0-9a-f]{40}$ ]] || fail "to'liq commit raqami kutilgan edi"
  image=$repository:$commit

  cd "$(dirname "${BASH_SOURCE[0]}")/.."
  exec 9> .git/deploy.lock
  flock -n 9 || fail "boshqa yangilash ketyapti"
  [ -f .env ] || fail ".env topilmadi"

  docker info >/dev/null 2>&1 || docker_command=(sudo -n docker)

  git fetch --quiet origin +refs/heads/main:refs/remotes/origin/main
  git merge-base --is-ancestor "$commit" origin/main || fail "bu commit main'da yo'q"

  container=$(compose_bot)
  [ -z "$container" ] || previous=$(run_docker inspect -f '{{.Config.Image}}' "$container")

  # Free the disk first: of this bot's images only the running one is kept. Other projects are not touched.
  for old in $(run_docker image ls --format "{{.Repository}}:{{.Tag}}" | grep -E "^($repository|ticket-radar-bot):" || true); do
    [ "$old" = "$previous" ] || [ "$old" = "$image" ] || run_docker image rm "$old" >/dev/null || true
  done

  [ -t 0 ] || IFS= read -r token || true
  registry_config=$(mktemp -d)
  # shellcheck disable=SC2064
  trap "rm -rf '$registry_config' 2>/dev/null || sudo -n rm -rf '$registry_config'" EXIT
  if [ -n "$token" ]; then
    printf '%s' "$token" | run_docker --config "$registry_config" login ghcr.io -u github --password-stdin >/dev/null 2>&1 \
      || fail "ghcr.io ga kirib bo'lmadi"
  fi
  run_docker --config "$registry_config" pull --quiet "$image"

  # Only after the pull succeeded. Refuses to overwrite files edited on the server.
  git checkout --quiet --detach "$commit"

  if start "$image" && settled; then
    echo "Bot yangilandi: ${commit:0:7}"
    return
  fi

  [ -n "$previous" ] && [ "$previous" != "$image" ] || fail "yangi versiya ishga tushmadi"
  echo "Yangi versiya ishga tushmadi, oldingisi qaytarilyapti." >&2
  if ! start "$previous" || ! settled; then fail "oldingi versiya ham ishga tushmadi"; fi
  fail "yangi versiya ishga tushmadi, bot oldingi versiyada ishlayapti"
}

main "$@"
exit
