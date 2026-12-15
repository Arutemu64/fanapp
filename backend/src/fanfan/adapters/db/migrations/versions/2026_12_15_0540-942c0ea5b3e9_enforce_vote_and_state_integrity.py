"""enforce_vote_and_state_integrity

Revision ID: 942c0ea5b3e9
Revises: e71b302be4d9
Create Date: 2026-12-15 05:40:29.132719

"""

from alembic import op

# revision identifiers, used by Alembic.
revision = "942c0ea5b3e9"
down_revision = "e71b302be4d9"
branch_labels = None
depends_on = None


_IMPORT_KEYS = (
    ("nominations", "uq_nominations_code", ["code"]),
    ("nominations", "uq_nominations_title", ["title"]),
    (
        "participants",
        "uq_participants_nomination_id",
        ["nomination_id", "voting_number"],
    ),
)


def upgrade() -> None:
    for table, name, columns in _IMPORT_KEYS:
        op.drop_constraint(name, table, type_="unique")
        op.create_unique_constraint(name, table, columns, deferrable=True)

    op.create_check_constraint(
        op.f("ck_mailings_total_count_nonnegative"),
        "mailings",
        "total_count >= 0",
        postgresql_not_valid=True,
    )
    op.create_check_constraint(
        op.f("ck_notification_deliveries_attempts_nonnegative"),
        "notification_deliveries",
        "attempts >= 0",
        postgresql_not_valid=True,
    )
    op.create_check_constraint(
        op.f("ck_notification_deliveries_valid_lease"),
        "notification_deliveries",
        "(status = 'sending') = (lease IS NOT NULL)",
        postgresql_not_valid=True,
    )
    op.create_unique_constraint(
        "uq_participants_id_nomination", "participants", ["id", "nomination_id"]
    )
    op.create_check_constraint(
        op.f("ck_rate_limits_hits_nonnegative"),
        "rate_limits",
        "hits >= 0",
        postgresql_not_valid=True,
    )
    op.create_check_constraint(
        op.f("ck_schedule_duration_nonnegative"),
        "schedule",
        "duration_seconds >= 0",
        postgresql_not_valid=True,
    )
    op.create_check_constraint(
        op.f("ck_subscriptions_valid_lead_minutes"),
        "subscriptions",
        "lead_minutes BETWEEN 1 AND 240",
        postgresql_not_valid=True,
    )
    op.create_check_constraint(
        op.f("ck_sync_runs_valid_time_range"),
        "sync_runs",
        "finished_at >= started_at",
        postgresql_not_valid=True,
    )
    op.create_check_constraint(
        op.f("ck_ticket_batches_amount_positive"),
        "ticket_batches",
        "amount > 0",
        postgresql_not_valid=True,
    )

    op.create_foreign_key(
        "fk_votes_participant_nomination",
        "votes",
        "participants",
        ["participant_id", "nomination_id"],
        ["id", "nomination_id"],
        onupdate="CASCADE",
        ondelete="CASCADE",
        postgresql_not_valid=True,
    )

    # The participant is authoritative. A duplicate vote aborts this revision
    # for manual resolution rather than discarding either ballot.
    op.execute("""
        UPDATE votes AS v SET nomination_id = p.nomination_id
        FROM participants AS p
        WHERE v.participant_id = p.id AND v.nomination_id <> p.nomination_id
    """)
    op.drop_constraint(
        op.f("fk_votes_participant_id_participants"), "votes", type_="foreignkey"
    )


def downgrade() -> None:
    for table, name, columns in _IMPORT_KEYS:
        op.drop_constraint(name, table, type_="unique")
        op.create_unique_constraint(name, table, columns)

    op.drop_constraint("fk_votes_participant_nomination", "votes", type_="foreignkey")
    op.create_foreign_key(
        op.f("fk_votes_participant_id_participants"),
        "votes",
        "participants",
        ["participant_id"],
        ["id"],
        ondelete="CASCADE",
    )
    op.drop_constraint(
        op.f("ck_ticket_batches_amount_positive"), "ticket_batches", type_="check"
    )
    op.drop_constraint(
        op.f("ck_sync_runs_valid_time_range"), "sync_runs", type_="check"
    )
    op.drop_constraint(
        op.f("ck_subscriptions_valid_lead_minutes"), "subscriptions", type_="check"
    )
    op.drop_constraint(
        op.f("ck_schedule_duration_nonnegative"), "schedule", type_="check"
    )
    op.drop_constraint(
        op.f("ck_rate_limits_hits_nonnegative"), "rate_limits", type_="check"
    )
    op.drop_constraint("uq_participants_id_nomination", "participants", type_="unique")
    op.drop_constraint(
        op.f("ck_notification_deliveries_valid_lease"),
        "notification_deliveries",
        type_="check",
    )
    op.drop_constraint(
        op.f("ck_notification_deliveries_attempts_nonnegative"),
        "notification_deliveries",
        type_="check",
    )
    op.drop_constraint(
        op.f("ck_mailings_total_count_nonnegative"), "mailings", type_="check"
    )
