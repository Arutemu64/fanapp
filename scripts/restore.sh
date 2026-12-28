#!/bin/sh
# Run from the deployment directory with production Compose settings.
set -eu

fail() {
    echo "$*" >&2
    exit 1
}

case "${1:-}:$#" in
    verify:2|restore:2) ;;
    verify:4) [ "$3" = --expect-user ] && [ -n "$4" ] || fail "Supply --expect-user EMAIL." ;;
    *) fail "Usage: sh scripts/restore.sh verify DUMP [--expect-user EMAIL] | restore DUMP" ;;
esac
[ -f "$2" ] && [ -r "$2" ] && [ -s "$2" ] ||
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
owner=$(db printenv APP_USER < /dev/null)
db createdb --template=template0 --owner="$owner" "$stage" < /dev/null
echo "Restoring into $stage. If verification fails, inspect this database manually."
db pg_restore --single-transaction --exit-on-error --dbname="$stage" < "$2"
inspect_stage() {
    db psql -X -v ON_ERROR_STOP=1 --username="$owner" --dbname="$stage" "$@"
}

inspect_stage -c 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1;' < /dev/null
inspect_stage -c 'SELECT (SELECT count(*) FROM public."Users") AS users,
                         (SELECT count(*) FROM public."ScheduleEntries") AS schedule;' < /dev/null

if [ "$1" = verify ]; then
    if [ "$#" = 4 ]; then
        found=$(inspect_stage -At -v expected_email="$4" <<'SQL'
SELECT EXISTS (SELECT 1 FROM public."Users" WHERE "Email" = :'expected_email');
SQL
        )
        [ "$found" = t ] || fail "Expected user missing from restored database $stage."
    fi
    db dropdb "$stage"
    exit 0
fi

echo "Check counts and revision. The current $target will become $original."
printf 'Type the current database name to stop services and switch databases: '
read -r answer
[ "$answer" = "$target" ] || fail "Cancelled. Staging database retained as $stage."
echo "Keep traffic blocked and services stopped until you verify the active database."
docker compose stop api frontend pgbackup
db psql -X -v ON_ERROR_STOP=1 --dbname=postgres \
    -v live="$target" -v old="$original" -v stage="$stage" <<'SQL'
BEGIN;
ALTER DATABASE :"live" RENAME TO :"old";
ALTER DATABASE :"stage" RENAME TO :"live";
COMMIT;
SQL
echo "Switched to the restored database. Previous database: $original. Services remain stopped."
