using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class Schedule : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ScheduleEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<string>(type: "text", nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: true),
                Title = table.Column<string>(type: "text", nullable: false),
                DurationSeconds = table.Column<int>(type: "integer", nullable: false),
                NominationTitle = table.Column<string>(type: "text", nullable: true),
                IsCurrent = table.Column<bool>(type: "boolean", nullable: false),
                IsSkipped = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScheduleEntries", x => x.Id);
                table.CheckConstraint("CK_ScheduleEntries_State", "(\"Type\" = 'Event' AND \"DurationSeconds\" > 0 AND NOT (\"IsSkipped\" AND \"IsCurrent\"))\nOR (\"Type\" = 'BlockStart' AND \"DurationSeconds\" = 0 AND \"Number\" IS NULL\n    AND \"NominationTitle\" IS NULL AND NOT \"IsCurrent\" AND NOT \"IsSkipped\")");
            });

        migrationBuilder.Sql("""
            ALTER TABLE "ScheduleEntries" ADD CONSTRAINT "UQ_ScheduleEntries_SortOrder"
                UNIQUE ("SortOrder") DEFERRABLE INITIALLY DEFERRED
            """);

        migrationBuilder.CreateTable(
            name: "ScheduleChanges",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<string>(type: "text", nullable: false),
                ChangedEventId = table.Column<Guid>(type: "uuid", nullable: true),
                RelatedEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                UserId = table.Column<Guid>(type: "uuid", nullable: true),
                MailingId = table.Column<Guid>(type: "uuid", nullable: false),
                NextEventChanged = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScheduleChanges", x => x.Id);
                table.ForeignKey(
                    name: "FK_ScheduleChanges_ScheduleEntries_ChangedEventId",
                    column: x => x.ChangedEventId,
                    principalTable: "ScheduleEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ScheduleChanges_ScheduleEntries_RelatedEntryId",
                    column: x => x.RelatedEntryId,
                    principalTable: "ScheduleEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ScheduleChanges_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "ScheduleSubscriptions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                EventId = table.Column<Guid>(type: "uuid", nullable: false),
                LeadMinutes = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScheduleSubscriptions", x => x.Id);
                table.CheckConstraint("CK_ScheduleSubscriptions_LeadMinutes", "\"LeadMinutes\" BETWEEN 1 AND 240");
                table.ForeignKey(
                    name: "FK_ScheduleSubscriptions_ScheduleEntries_EventId",
                    column: x => x.EventId,
                    principalTable: "ScheduleEntries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ScheduleSubscriptions_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ScheduleChanges_ChangedEventId",
            table: "ScheduleChanges",
            column: "ChangedEventId");

        migrationBuilder.CreateIndex(
            name: "IX_ScheduleChanges_RelatedEntryId",
            table: "ScheduleChanges",
            column: "RelatedEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_ScheduleChanges_UserId",
            table: "ScheduleChanges",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_ScheduleEntries_IsCurrent",
            table: "ScheduleEntries",
            column: "IsCurrent",
            unique: true,
            filter: "\"IsCurrent\"");

        migrationBuilder.CreateIndex(
            name: "IX_ScheduleEntries_Number",
            table: "ScheduleEntries",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ScheduleSubscriptions_EventId",
            table: "ScheduleSubscriptions",
            column: "EventId");

        migrationBuilder.CreateIndex(
            name: "IX_ScheduleSubscriptions_UserId_EventId",
            table: "ScheduleSubscriptions",
            columns: ["UserId", "EventId"],
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ScheduleChanges");

        migrationBuilder.DropTable(
            name: "ScheduleSubscriptions");

        migrationBuilder.DropTable(
            name: "ScheduleEntries");
    }
}
