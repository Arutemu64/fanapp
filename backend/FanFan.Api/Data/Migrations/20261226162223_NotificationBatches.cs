using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261226162223_NotificationBatches : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "BatchId",
            table: "Notifications",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CurrentEventId",
            table: "Notifications",
            type: "uuid",
            nullable: true);

        migrationBuilder.Sql(
            """
            UPDATE "Notifications" n
            SET "BatchId" = COALESCE(
                (SELECT d."BatchId" FROM "NotificationDeliveries" d
                    WHERE d."NotificationId" = n."Id" LIMIT 1),
                n."Id"
            );
            ALTER TABLE "Notifications" ALTER COLUMN "BatchId" SET NOT NULL;

            UPDATE "Notifications" n SET "CurrentEventId" = c."ChangedEventId"
            FROM "ScheduleChanges" c
            WHERE n."MailingId" = c."MailingId" AND c."Type" = 'SetAsCurrent'
                AND (
                    (n."Type" = 'ScheduleChange' AND n."Path" = '/schedule')
                    OR (n."Type" = 'ScheduleSubscription' AND n."EventId" = c."ChangedEventId")
                );
            """);

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_BatchId",
            table: "Notifications",
            column: "BatchId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Notifications_BatchId",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "BatchId",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "CurrentEventId",
            table: "Notifications");
    }
}
