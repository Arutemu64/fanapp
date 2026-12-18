using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class Notifications : Migration
{
    private static readonly string[] CreatedAtIdColumns = ["CreatedAt", "Id"];
    private static readonly string[] DeliveryBatchChannelDueColumns = ["BatchId", "Channel", "DueAt"];
    private static readonly string[] DeliveryUniqueColumns = ["NotificationId", "Channel", "DestinationId"];
    private static readonly string[] NotificationUserCreatedAtColumns = ["UserId", "CreatedAt"];
    private static readonly bool[] NotificationUserCreatedAtDescending = [false, true];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "RemindedByChangeId",
            table: "ScheduleSubscriptions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Mailings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                Body = table.Column<string>(type: "text", nullable: true),
                RolesJson = table.Column<string>(type: "jsonb", nullable: true),
                TotalCount = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Mailings", x => x.Id);
                table.CheckConstraint("CK_Mailings_TotalCount_NonNegative", "\"TotalCount\" >= 0");
                table.ForeignKey(
                    name: "FK_Mailings_Users_ByUserId",
                    column: x => x.ByUserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "PushSubscriptions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Endpoint = table.Column<string>(type: "text", nullable: false),
                P256dh = table.Column<string>(type: "text", nullable: false),
                Auth = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PushSubscriptions", x => x.Id);
                table.ForeignKey(
                    name: "FK_PushSubscriptions_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Notifications",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "text", nullable: false),
                Body = table.Column<string>(type: "text", nullable: false),
                Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Path = table.Column<string>(type: "text", nullable: true),
                MailingId = table.Column<Guid>(type: "uuid", nullable: true),
                SeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                EventId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Notifications", x => x.Id);
                table.ForeignKey(
                    name: "FK_Notifications_Mailings_MailingId",
                    column: x => x.MailingId,
                    principalTable: "Mailings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_Notifications_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "NotificationDeliveries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NotificationId = table.Column<Guid>(type: "uuid", nullable: false),
                Channel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                DestinationId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Pending"),
                Attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true, defaultValueSql: "now()"),
                Lease = table.Column<Guid>(type: "uuid", nullable: true),
                LastError = table.Column<string>(type: "text", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NotificationDeliveries", x => x.Id);
                table.CheckConstraint("CK_NotificationDeliveries_Attempts_NonNegative", "\"Attempts\" >= 0");
                table.CheckConstraint("CK_NotificationDeliveries_ValidLease", "(\"Status\" = 'Sending') = (\"Lease\" IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_NotificationDeliveries_Notifications_NotificationId",
                    column: x => x.NotificationId,
                    principalTable: "Notifications",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ScheduleSubscriptions_RemindedByChangeId",
            table: "ScheduleSubscriptions",
            column: "RemindedByChangeId");

        migrationBuilder.CreateIndex(
            name: "IX_Mailings_ByUserId",
            table: "Mailings",
            column: "ByUserId");

        migrationBuilder.CreateIndex(
            name: "IX_Mailings_CreatedAt_Id",
            table: "Mailings",
            columns: CreatedAtIdColumns,
            descending: Array.Empty<bool>());

        migrationBuilder.CreateIndex(
            name: "IX_NotificationDeliveries_BatchId_Channel_DueAt",
            table: "NotificationDeliveries",
            columns: DeliveryBatchChannelDueColumns);

        migrationBuilder.CreateIndex(
            name: "IX_NotificationDeliveries_DueAt",
            table: "NotificationDeliveries",
            column: "DueAt",
            filter: "\"DueAt\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_NotificationDeliveries_NotificationId_Channel_DestinationId",
            table: "NotificationDeliveries",
            columns: DeliveryUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_CreatedAt",
            table: "Notifications",
            column: "CreatedAt");

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_MailingId",
            table: "Notifications",
            column: "MailingId");

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_UserId_CreatedAt",
            table: "Notifications",
            columns: NotificationUserCreatedAtColumns,
            descending: NotificationUserCreatedAtDescending);

        migrationBuilder.CreateIndex(
            name: "IX_PushSubscriptions_Endpoint",
            table: "PushSubscriptions",
            column: "Endpoint",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PushSubscriptions_UserId",
            table: "PushSubscriptions",
            column: "UserId");

        migrationBuilder.AddForeignKey(
            name: "FK_ScheduleSubscriptions_ScheduleChanges_RemindedByChangeId",
            table: "ScheduleSubscriptions",
            column: "RemindedByChangeId",
            principalTable: "ScheduleChanges",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_ScheduleSubscriptions_ScheduleChanges_RemindedByChangeId",
            table: "ScheduleSubscriptions");

        migrationBuilder.DropTable(
            name: "NotificationDeliveries");

        migrationBuilder.DropTable(
            name: "PushSubscriptions");

        migrationBuilder.DropTable(
            name: "Notifications");

        migrationBuilder.DropTable(
            name: "Mailings");

        migrationBuilder.DropIndex(
            name: "IX_ScheduleSubscriptions_RemindedByChangeId",
            table: "ScheduleSubscriptions");

        migrationBuilder.DropColumn(
            name: "RemindedByChangeId",
            table: "ScheduleSubscriptions");
    }
}
