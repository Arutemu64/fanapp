#!/usr/bin/env bash
# No arguments builds the local image. CI passes a registry prefix and a release tag.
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
        docker image rm "$prefix:$tag" >/dev/null 2>&1 || true
    fi
    rm -rf "$work"
    return "$status"
}
prefix=${1:-$project}
tag=${2:-local}
trap cleanup EXIT
if [[ $# == 0 ]]; then
    docker build -t "$prefix:$tag" --build-arg APP_BUILD="$(git rev-parse HEAD)" \
        --build-arg APP_VERSION="$(dotnet msbuild backend/FanFan.Api -getProperty:Version)" .
elif [[ $# == 2 ]]; then
    docker pull "$prefix:$tag"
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
' -e 's/^:80 {/https:\/\/127.0.0.1 {/' -e 's/127.0.0.1:8000/fanapp-app:8080/' deploy/Caddyfile.example > "$work/Caddyfile"
cd "$work"
# The image user writes its own 0600 key inside the private temporary directory.
mkdir -m 733 secrets
docker run --rm --network none -v "$work/secrets:/keys" "$prefix:$tag" generate-vapid /keys >/dev/null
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
Client__Sentry__Environment=smoke
Client__Sentry__TracesSampleRate=0
SETTINGS
compose up -d proxy
authority=$(compose port proxy 443)
site="https://$authority"
echo "Web__PublicUrl=$site/" >> .env
compose run --rm --no-deps -T app doctor --production
compose up -d --wait --wait-timeout 180 app
wait_for_api() {
    curl -kfsS --max-time 5 --retry 30 --retry-delay 2 --retry-all-errors "$site/api/debug/ready" -o /dev/null
}
wait_for_api
if compose logs app | grep -F '42P01'; then
    echo "The API queried a missing table during startup." >&2
    exit 1
fi
email=smoke@example.org
password=$(openssl rand -hex 20)
printf '%s\n' "$password" | compose exec -T app dotnet FanFan.Api.dll users create SmokeUser "$email" --role visitor
# Chromium checks the worker's certificate separately from the page.
proxy_key=$(openssl s_client -connect "$authority" </dev/null 2>/dev/null |
    openssl x509 -pubkey -noout | openssl pkey -pubin -outform DER |
    openssl dgst -sha256 -binary | openssl base64 -A)
(cd "$root" && printf '%s' "$password" | node scripts/smoke.mjs "$site" "$proxy_key")
# Reuse this exact image and origin. An installed PWA must see a worker update.
curl -kfsS "$site/service-worker.js" -o before.js
sed 's/^Client__Sentry__Environment=smoke$/Client__Sentry__Environment=changed/' .env > changed.env
mv changed.env .env
compose up -d --wait --wait-timeout 180 app
wait_for_api
curl -kfsS "$site/service-worker.js" -o after.js
if cmp -s before.js after.js; then
    echo "The service worker did not update after configuration changed." >&2
    exit 1
fi
compose run --rm --no-deps -T --user "$(id -u):$(id -g)" pgbackup /backup.sh
"${isolated[@]}" sh "$root/scripts/restore.sh" verify backups/daily/smoke-latest.dump --expect-user "$email"
