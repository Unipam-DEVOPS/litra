#!/usr/bin/env bash
# Eseguire come utente Linux del servizio/runner con accesso a Docker.
set -euo pipefail
set +x
umask 077
cd "$(dirname "$0")/.."
export LITRA_HOME=/opt/docker/litra
export LITRA_UID="$(id -u)" LITRA_GID="$(id -g)"
if [[ "$LITRA_UID" == 0 ]]; then
  echo 'Usa lo stesso utente non root per installazione e runner.' >&2
  exit 2
fi
action=${1:-status}
config="$LITRA_HOME/.env.prod"
password="$LITRA_HOME/secrets/sql_password"
state="$LITRA_HOME/current"
if [[ ! -d "$LITRA_HOME" || ! -w "$LITRA_HOME" ]]; then
  echo "Predisponi $LITRA_HOME come indicato nella guida." >&2
  exit 2
fi
exec 9>"$LITRA_HOME/.deploy.lock"
flock -n 9 || { echo 'Un rilascio Litra è già in corso.' >&2; exit 1; }

if [[ "$action" == prepare ]]; then
  mkdir -p "$LITRA_HOME/secrets"
  chmod 700 "$LITRA_HOME/secrets"
  if [[ ! -e "$config" ]]; then cp .env.prod.example "$config"; fi
  if [[ ! -s "$password" ]]; then
    read -r -s -p 'Password SQL di litra_api: ' secret
    printf '\n'
    [[ -n "$secret" ]] || { echo 'Password mancante.' >&2; exit 2; }
    printf '%s' "$secret" > "$password"
    unset secret
  fi
  chmod 600 "$password" "$config"
  echo "Controlla $config prima del primo avvio."
  exit 0
fi
[[ -s "$config" && -r "$password" && -s "$password" ]] || { echo 'Esegui prima prepare.' >&2; exit 2; }
unset COMPOSE_FILE COMPOSE_ENV_FILES COMPOSE_PROFILES LITRA_NETWORKS LITRA_SQL_PORT LITRA_SQL_CERT_NAME
compose=(docker compose --project-name litra-prod --env-file "$config" -f docker-compose.prod.yml)
if [[ -s "$LITRA_HOME/secrets/sql-ca.pem" ]]; then compose+=(-f deploy/compose.ca.yml); fi
previous=""
if [[ -s "$state" ]]; then previous=$(cat "$state"); fi
export LITRA_VERSION=${2:-${previous:-1.2.0}}
[[ "$LITRA_VERSION" =~ ^[A-Za-z0-9][A-Za-z0-9._-]{0,80}$ ]] || { echo 'Versione non valida.' >&2; exit 2; }
"${compose[@]}" config --quiet
case "$action" in
  status)
    "${compose[@]}" ps
    exit 0 ;;
  init|deploy)
    if [[ "$action" == init && -f "litra-api-$LITRA_VERSION.tar.gz" ]]; then
      docker load --input "litra-api-$LITRA_VERSION.tar.gz"
    else
      "${compose[@]}" build api
    fi ;;
  rollback)
    [[ -n "${2:-}" ]] || { echo 'Specifica la versione da ripristinare.' >&2; exit 2; }
    docker image inspect "litra-api:$LITRA_VERSION" >/dev/null ;;
  *)
    echo 'Uso: bash deploy/litra.sh prepare|init|deploy|status|rollback [versione]' >&2
    exit 2 ;;
esac
if [[ "$action" == init ]]; then
  read -r -p 'Username del primo amministratore: ' username
  read -r -s -p 'Password di Litra (12-128 caratteri): ' admin
  printf '\n'
  read -r -s -p 'Ripeti la password: ' confirmation
  printf '\n'
  [[ -n "$username" && -n "$admin" && "$admin" == "$confirmation" ]] || { echo 'Credenziali incomplete o differenti.' >&2; exit 2; }
  printf '%s\n%s\n' "$username" "$admin" | "${compose[@]}" run --rm --no-deps -T --pull never api --bootstrap-admin
  unset admin confirmation username
fi
start_service() {
  "${compose[@]}" up -d --no-build --pull never --force-recreate --wait --wait-timeout 120 api
}
if ! start_service; then
  echo 'Avvio fallito. Consulta i log del servizio litra-prod.' >&2
  if [[ -n "$previous" && "$previous" != "$LITRA_VERSION" ]] && docker image inspect "litra-api:$previous" >/dev/null 2>&1; then
    export LITRA_VERSION="$previous"
    echo "Tentativo di ripristino immagine $previous." >&2
    start_service || { echo 'Ripristino fallito. Verifica database e configurazione.' >&2; exit 1; }
  fi
  exit 1
fi
printf '%s\n' "$LITRA_VERSION" > "$state.next"
mv -f "$state.next" "$state"
echo "Litra $LITRA_VERSION attiva. Controlla http://10.0.1.42:8181/health da una postazione ammessa."
