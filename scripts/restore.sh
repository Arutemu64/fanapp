#!/bin/sh
# Run from the deployment directory with production Compose settings.
set -eu

fail() {
    echo "$*" >&2
    exit 1
}

case "${1:-}" in
    verify|restore) ;;
    *) fail "Usage: sh scripts/restore.sh verify|restore DUMP" ;;
esac
[ "$#" = 2 ] && [ -f "$2" ] && [ -r "$2" ] && [ -s "$2" ] ||
    fail "Supply a readable, nonempty dump file."

db() {
    docker compose exec -T db sh -ec 'export PGUSER="${POSTGRES_USER:?}"; exec "$@"' sh "$@"
}

target=$(db printenv POSTGRES_DB < /dev/null)
case "$target" in
    ''|postgres|template[01]|*[!a-zA-Z0-9_]*) fail "Unsupported database name" ;;
esac
suffix=$(date -u +%Y%m%d%H%M%S)_$$
stage=fanapp_check_$suffix
original=fanapp_previous_$suffix

db pg_restore --list < "$2" > /dev/null
db createdb --template=template0 "$stage" < /dev/null
echo "Restoring into $stage. If verification fails, inspect this database manually."
db pg_restore --single-transaction --exit-on-error --dbname="$stage" < "$2"
inspect_stage() {
    db psql -X -v ON_ERROR_STOP=1 --dbname="$stage" "$@" < /dev/null
}

inspect_stage -c 'SELECT version_num AS revision FROM public.alembic_version;'
# Migration d3e4f5a6b7c8 renamed the table. Inspect the dump before migrations run.
schedule=$(inspect_stage -Atc "SELECT tablename FROM pg_catalog.pg_tables
    WHERE schemaname = 'public' AND tablename IN ('schedule', 'schedule_events');")
case "$schedule" in
    schedule|schedule_events) ;;
    *) fail "Expected exactly one schedule table in $stage." ;;
esac
inspect_stage -c "SELECT (SELECT count(*) FROM public.users) AS users,
                         (SELECT count(*) FROM public.$schedule) AS schedule;"

if [ "$1" = verify ]; then
    db dropdb "$stage"
    exit 0
fi

echo "Check counts and revision. The current $target will become $original."
printf 'Type the current database name to stop services and switch databases: '
read -r answer
[ "$answer" = "$target" ] || fail "Cancelled. Staging database retained as $stage."
echo "Keep traffic blocked and services stopped until you verify the active database."
docker compose stop api frontend migration worker pgbackup
db psql -X -v ON_ERROR_STOP=1 --dbname=postgres \
    -v live="$target" -v old="$original" -v stage="$stage" <<'SQL'
BEGIN;
ALTER DATABASE :"live" RENAME TO :"old";
ALTER DATABASE :"stage" RENAME TO :"live";
COMMIT;
SQL
echo "Switched to the restored database. Previous database: $original. Services remain stopped."
