using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261221082223_RemoveAutomationAccounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE "ScheduleChanges" ADD COLUMN "Origin" text;
            UPDATE "ScheduleChanges"
            SET "Origin" = CASE WHEN "UserId" = '00000000-0000-0000-0000-000000000001'
                THEN 'FestEngine' ELSE 'User' END;
            ALTER TABLE "ScheduleChanges" ALTER COLUMN "Origin" SET NOT NULL;

            ALTER TABLE app_settings ADD COLUMN fest_engine_enabled boolean;
            UPDATE app_settings SET fest_engine_enabled = EXISTS (
                SELECT 1 FROM "UserPermissions"
                WHERE "UserId" = '00000000-0000-0000-0000-000000000001'
                  AND "Permission" IN ('schedule:manage', '*')
            );
            ALTER TABLE app_settings ALTER COLUMN fest_engine_enabled SET NOT NULL;

            -- Foreign keys clear attribution and cascade the automation accounts' grants.
            DELETE FROM "Users" WHERE "Id" IN (
                '00000000-0000-0000-0000-000000000000',
                '00000000-0000-0000-0000-000000000001'
            );
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.InsertData(
            table: "Users",
            columns: new[] { "Id", "AvatarSeed", "CreatedAt", "Email", "HashedPassword", "Number", "ReceiveTelegramNotifications", "Role", "UpdatedAt", "Username" },
            values: new object[] { new Guid("00000000-0000-0000-0000-000000000000"), "system", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, null, 0, true, "organizer", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "system" });

        migrationBuilder.InsertData(
            table: "Users",
            columns: new[] { "Id", "AvatarSeed", "CreatedAt", "Email", "HashedPassword", "Number", "Role", "UpdatedAt", "Username" },
            values: new object[] { new Guid("00000000-0000-0000-0000-000000000001"), "festengine", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, null, 1, "organizer", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "festengine-bot" });

        migrationBuilder.Sql(
            """
            INSERT INTO "UserPermissions" ("Id", "Permission", "UserId")
            SELECT '00000000-0000-0000-0000-000000000002', 'schedule:manage',
                   '00000000-0000-0000-0000-000000000001'
            FROM app_settings WHERE fest_engine_enabled;

            UPDATE "ScheduleChanges" SET "UserId" = '00000000-0000-0000-0000-000000000001'
            WHERE "Origin" = 'FestEngine';
            UPDATE "Mailings" SET "ByUserId" = '00000000-0000-0000-0000-000000000001'
            WHERE "Id" IN (SELECT "MailingId" FROM "ScheduleChanges" WHERE "Origin" = 'FestEngine');
            """);

        migrationBuilder.DropColumn(
            name: "Origin",
            table: "ScheduleChanges");

        migrationBuilder.DropColumn(
            name: "fest_engine_enabled",
            table: "app_settings");
    }
}
