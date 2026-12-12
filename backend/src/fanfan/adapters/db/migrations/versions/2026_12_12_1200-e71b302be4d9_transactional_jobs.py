"""Use transactional jobs and per-destination notification deliveries."""

from pathlib import Path

import sqlalchemy as sa
from alembic import op

revision = "e71b302be4d9"
down_revision = "3c1d9e7a4b52"
branch_labels = None
depends_on = None


def upgrade() -> None:
    # Freeze the vendor DDL so future package upgrades cannot change this revision.
    schema = Path(__file__).parents[1] / "procrastinate_3_12_0.sql"
    op.execute("CREATE SCHEMA jobstore")
    op.execute("SET LOCAL search_path TO jobstore")
    op.execute(sa.DDL(schema.read_text(encoding="utf-8").replace("%", "%%")))
    op.execute("SET LOCAL search_path TO DEFAULT")
    op.create_table(
        "notification_deliveries",
        sa.Column("id", sa.Uuid(), primary_key=True),
        sa.Column(
            "notification_id",
            sa.Uuid(),
            sa.ForeignKey("notifications.id", ondelete="CASCADE"),
            nullable=False,
        ),
        sa.Column("channel", sa.String(), nullable=False),
        sa.Column("destination_id", sa.Uuid(), nullable=False),
        sa.Column("batch_id", sa.Uuid(), nullable=False),
        sa.Column("status", sa.String(), nullable=False, server_default="pending"),
        sa.Column("attempts", sa.Integer(), nullable=False, server_default="0"),
        sa.Column(
            "due_at",
            sa.DateTime(timezone=True),
            nullable=True,
            server_default=sa.func.now(),
        ),
        sa.Column("lease", sa.Uuid()),
        sa.Column("last_error", sa.Text()),
        sa.Column(
            "created_at",
            sa.DateTime(timezone=True),
            nullable=False,
            server_default=sa.func.now(),
        ),
        sa.Column(
            "updated_at",
            sa.DateTime(timezone=True),
            nullable=False,
            server_default=sa.func.now(),
        ),
        sa.UniqueConstraint(
            "notification_id",
            "channel",
            "destination_id",
            name="uq_delivery_destination",
        ),
        sa.CheckConstraint(
            "channel IN ('telegram', 'vk', 'push')", name="delivery_channel"
        ),
        sa.CheckConstraint(
            "status IN ('pending', 'sending', 'accepted', 'skipped', 'failed', 'retry', 'ambiguous')",
            name="delivery_status",
        ),
    )
    op.create_index(
        "ix_delivery_batch",
        "notification_deliveries",
        ["batch_id", "channel", "due_at"],
    )
    op.create_index(
        "ix_delivery_due",
        "notification_deliveries",
        ["due_at"],
        postgresql_where="due_at IS NOT NULL",
    )
    op.drop_table("outbox_events")
    op.execute("DROP FUNCTION outbox_notify()")


def downgrade() -> None:
    op.drop_table("notification_deliveries")
    op.execute("DROP SCHEMA jobstore CASCADE")
    op.execute("""CREATE TABLE outbox_events (
        id uuid CONSTRAINT pk_outbox_events PRIMARY KEY, subject text NOT NULL, payload jsonb NOT NULL,
        published_at timestamptz, created_at timestamptz NOT NULL DEFAULT now(),
        updated_at timestamptz NOT NULL DEFAULT now(), attempts integer NOT NULL DEFAULT 0,
        next_attempt_at timestamptz, last_error text, trace_headers jsonb
    )""")
    op.create_index(
        "ix_outbox_events_unpublished",
        "outbox_events",
        ["created_at"],
        postgresql_where="published_at IS NULL",
    )
    op.create_index("ix_outbox_events_published_at", "outbox_events", ["published_at"])
    op.execute("""CREATE FUNCTION outbox_notify() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN PERFORM pg_notify('outbox_new', ''); RETURN NULL; END; $$""")
    op.execute("""CREATE TRIGGER outbox_events_notify AFTER INSERT ON outbox_events
        FOR EACH STATEMENT EXECUTE FUNCTION outbox_notify()""")
