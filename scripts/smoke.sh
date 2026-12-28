#!/usr/bin/env bash
# No arguments builds local images. CI passes a registry prefix and a paired release tag.
set -euo pipefail
umask 077
root=$PWD
work=$(mktemp -d)
project=fanapp-smoke-$(openssl rand -hex 6)
files=compose.yaml:deploy/compose.prod.yaml:deploy/compose.smoke.yaml
# Do not inherit shell credentials, Compose project settings or the checkout's .env.
isolated=(env -i "PATH=$PATH" "HOME=$HOME" "COMPOSE_PROJECT_NAME=$project" "COMPOSE_FILE=$files" COMPOSE_PROFILES=ops)
compose() { "${isolated[@]}" docker compose "$@"; }
cleanup() {
    cd "$work" || return 1
    local status=0
    if [[ -f .env ]]; then
        compose down --volumes --timeout 5 --remove-orphans || status=$?
    fi
    if [[ $prefix == "$project" ]]; then
        docker image rm "$prefix-backend:$tag" "$prefix-frontend:$tag" >/dev/null 2>&1 || true
    fi
    rm -rf "$work"
    return "$status"
}
prefix=${1:-$project}
tag=${2:-local}
trap cleanup EXIT
if [[ $# == 0 ]]; then
    docker build -t "$prefix-backend:$tag" backend
    docker build -t "$prefix-frontend:$tag" --target prod --build-arg PUBLIC_SITE_URL=https://127.0.0.1 \
        --build-arg APP_VERSION="$(dotnet msbuild backend/FanFan.Api -getProperty:Version)" frontend
elif [[ $# == 2 ]]; then
    docker pull "$prefix-backend:$tag"
    docker pull "$prefix-frontend:$tag"
else
    echo "Usage: bash scripts/smoke.sh [IMAGE_PREFIX IMAGE_TAG]" >&2
    exit 2
fi

mkdir "$work/deploy" "$work/backups"
cp compose.yaml "$work/"
cp deploy/{init-db.sql,compose.prod.yaml,compose.smoke.yaml} "$work/deploy/"
chmod 644 "$work/deploy/init-db.sql"
sed -e '1a\
    default_sni 127.0.0.1
' -e 's/^:80 {/https:\/\/127.0.0.1 {/' -e 's/127.0.0.1:8000/fanapp-api:8080/' \
    -e 's/127.0.0.1:3000/fanapp-frontend:80/' deploy/Caddyfile.example > "$work/Caddyfile"
cd "$work"
# The image user writes its own 0600 key inside the private temporary directory.
mkdir -m 733 secrets
docker run --rm --network none -v "$work/secrets:/keys" "$prefix-backend:$tag" generate-vapid /keys >/dev/null
cat > .env <<SETTINGS
IMAGE_PREFIX=$prefix
IMAGE_TAG=$tag
Database__User=smoke_app
Database__Name=smoke
Database__Password=$(openssl rand -hex 32)
Web__SecretKey=$(openssl rand -hex 32)
Altcha__HmacKey=$(openssl rand -hex 32)
Push__Subscriber=smoke@example.org
Mail__Host=127.0.0.1
Mail__Port=587
Mail__Username=fixture
Mail__Password=fixture
Mail__Sender=smoke@example.org
SETTINGS
compose up -d proxy
site="https://$(compose port proxy 443)"
echo "Web__PublicUrl=$site/" >> .env
compose run --rm --no-deps -T api doctor --production
compose up -d --wait --wait-timeout 180 api frontend
curl -kfsS --max-time 5 --retry 30 --retry-delay 2 --retry-all-errors "$site/api/debug/ready" -o /dev/null
if compose logs api | grep -F '42P01'; then
    echo "The API queried a missing table during startup." >&2
    exit 1
fi
email=smoke@example.org
password=$(openssl rand -hex 20)
printf '%s\n' "$password" | compose exec -T api dotnet FanFan.Api.dll users create SmokeUser "$email" --role visitor
(cd "$root" && printf '%s' "$password" | node scripts/smoke.mjs "$site")
compose run --rm --no-deps -T --user "$(id -u):$(id -g)" pgbackup /backup.sh
"${isolated[@]}" sh "$root/scripts/restore.sh" verify backups/daily/smoke-latest.dump --expect-user "$email"
