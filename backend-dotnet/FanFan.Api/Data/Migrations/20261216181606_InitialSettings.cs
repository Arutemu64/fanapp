using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class InitialSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "app_settings",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                festival_starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                festival_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                voting_starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                voting_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                quest_enabled = table.Column<bool>(type: "boolean", nullable: false),
                quest_max_award = table.Column<int>(type: "integer", nullable: false),
                quest_cancel_window_minutes = table.Column<int>(type: "integer", nullable: false),
                schedule_changeover_seconds = table.Column<int>(type: "integer", nullable: false),
                announcement_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                tcloud_event_roles = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_app_settings", x => x.id);
                table.CheckConstraint("ck_app_settings_announcement_cooldown", "announcement_cooldown_seconds >= 0");
                table.CheckConstraint("ck_app_settings_festival_range", "festival_ends_at > festival_starts_at");
                table.CheckConstraint("ck_app_settings_quest_cancel_window", "quest_cancel_window_minutes >= 0 AND quest_cancel_window_minutes <= 1440");
                table.CheckConstraint("ck_app_settings_quest_max_award", "quest_max_award >= 1 AND quest_max_award <= 10000");
                table.CheckConstraint("ck_app_settings_schedule_changeover", "schedule_changeover_seconds >= 0");
                table.CheckConstraint("ck_app_settings_single_row", "id = 1");
                table.CheckConstraint("ck_app_settings_voting_range", "(voting_starts_at IS NULL AND voting_ends_at IS NULL) OR (voting_starts_at IS NOT NULL AND voting_ends_at IS NOT NULL AND voting_ends_at > voting_starts_at)");
            });

        migrationBuilder.InsertData(
            table: "app_settings",
            columns: [ "id", "announcement_cooldown_seconds", "festival_ends_at", "festival_starts_at", "quest_cancel_window_minutes", "quest_enabled", "quest_max_award", "schedule_changeover_seconds", "tcloud_event_roles", "updated_at", "voting_ends_at", "voting_starts_at" ],
            values: new object[] { 1, 10, new DateTimeOffset(new DateTime(2027, 3, 13, 16, 30, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), new DateTimeOffset(new DateTime(2027, 3, 13, 8, 30, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), 15, false, 100, 30, "{}", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, null });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "app_settings");
    }
}
