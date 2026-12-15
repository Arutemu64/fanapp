"""Validate existing rows and index user and ticket pagination."""

from alembic import op

revision = "4f517e8253cc"
down_revision = "942c0ea5b3e9"
branch_labels = None
depends_on = None

_INDEXES = (
    ("ix_users_created_at_id", "users"),
    ("ix_tickets_created_at_id", "tickets"),
)


def upgrade() -> None:
    # Release the previous revision's DDL locks before scanning populated tables.
    # Retrying after a failed concurrent build must also replace invalid indexes.
    with op.get_context().autocommit_block():
        for name, table in _INDEXES:
            op.drop_index(
                name, table_name=table, if_exists=True, postgresql_concurrently=True
            )
            op.create_index(
                name, table, ["created_at", "id"], postgresql_concurrently=True
            )

    # Report invalid historical data for review, never clamp or delete it.
    op.execute(
        "ALTER TABLE mailings VALIDATE CONSTRAINT ck_mailings_total_count_nonnegative"
    )
    op.execute(
        "ALTER TABLE notification_deliveries VALIDATE CONSTRAINT ck_notification_deliveries_attempts_nonnegative"
    )
    op.execute(
        "ALTER TABLE notification_deliveries VALIDATE CONSTRAINT ck_notification_deliveries_valid_lease"
    )
    op.execute(
        "ALTER TABLE rate_limits VALIDATE CONSTRAINT ck_rate_limits_hits_nonnegative"
    )
    op.execute(
        "ALTER TABLE schedule VALIDATE CONSTRAINT ck_schedule_duration_nonnegative"
    )
    op.execute(
        "ALTER TABLE subscriptions VALIDATE CONSTRAINT ck_subscriptions_valid_lead_minutes"
    )
    op.execute(
        "ALTER TABLE sync_runs VALIDATE CONSTRAINT ck_sync_runs_valid_time_range"
    )
    op.execute(
        "ALTER TABLE ticket_batches VALIDATE CONSTRAINT ck_ticket_batches_amount_positive"
    )
    op.execute("ALTER TABLE votes VALIDATE CONSTRAINT fk_votes_participant_nomination")


def downgrade() -> None:
    with op.get_context().autocommit_block():
        for name, table in _INDEXES:
            op.drop_index(
                name, table_name=table, if_exists=True, postgresql_concurrently=True
            )
    # Validated constraints remain enforced until the preceding revision drops them.
