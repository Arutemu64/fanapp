"""Compose health check for the single background worker."""

import psycopg

from fanfan.adapters.config.parsers import get_database_config


def main() -> None:
    with psycopg.connect(
        get_database_config().psycopg_dsn(), connect_timeout=3
    ) as conn:
        row = conn.execute("""
            SELECT 1 FROM jobstore.procrastinate_workers
            WHERE last_heartbeat > now() - interval '45 seconds'
            LIMIT 1
        """).fetchone()
        if row is None:
            raise SystemExit(1)


if __name__ == "__main__":
    main()
