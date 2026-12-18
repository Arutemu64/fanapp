using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class TicketsAndSync : Migration
{
    private static readonly string[] CreatedAtIdIndexColumns = ["CreatedAt", "Id"];
    private static readonly string[] TicketscloudSaleIndexColumns = ["TicketscloudOrderId", "TicketscloudTicketId"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SyncRuns",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Result = table.Column<string>(type: "text", nullable: true),
                Error = table.Column<string>(type: "text", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SyncRuns", x => x.Id);
                table.CheckConstraint("CK_SyncRuns_ValidTimeRange", "\"FinishedAt\" IS NULL OR \"StartedAt\" IS NULL OR \"FinishedAt\" >= \"StartedAt\"");
                table.ForeignKey(
                    name: "FK_SyncRuns_Users_ByUserId",
                    column: x => x.ByUserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "TicketBatches",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Amount = table.Column<int>(type: "integer", nullable: false),
                IssuedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TicketBatches", x => x.Id);
                table.CheckConstraint("CK_TicketBatches_Amount_Positive", "\"Amount\" > 0");
                table.CheckConstraint("CK_TicketBatches_Role", "\"Role\" IN ('visitor', 'participant', 'volunteer', 'organizer')");
                table.ForeignKey(
                    name: "FK_TicketBatches_Users_IssuedByUserId",
                    column: x => x.IssuedByUserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "Tickets",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Barcode = table.Column<string>(type: "text", nullable: false),
                Role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "visitor"),
                IssuedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                UsedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                TicketscloudTicketId = table.Column<string>(type: "text", nullable: true),
                TicketscloudOrderId = table.Column<string>(type: "text", nullable: true),
                RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                BatchId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Tickets", x => x.Id);
                table.CheckConstraint("CK_Tickets_Role", "\"Role\" IN ('visitor', 'participant', 'volunteer', 'organizer')");
                table.ForeignKey(
                    name: "FK_Tickets_TicketBatches_BatchId",
                    column: x => x.BatchId,
                    principalTable: "TicketBatches",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_Tickets_Users_IssuedByUserId",
                    column: x => x.IssuedByUserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_Tickets_Users_UsedByUserId",
                    column: x => x.UsedByUserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SyncRuns_ByUserId",
            table: "SyncRuns",
            column: "ByUserId");

        migrationBuilder.CreateIndex(
            name: "IX_SyncRuns_Source",
            table: "SyncRuns",
            column: "Source",
            unique: true,
            filter: "\"FinishedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_TicketBatches_IssuedByUserId",
            table: "TicketBatches",
            column: "IssuedByUserId");

        migrationBuilder.CreateIndex(
            name: "IX_Tickets_Barcode",
            table: "Tickets",
            column: "Barcode",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Tickets_BatchId",
            table: "Tickets",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_Tickets_CreatedAt_Id",
            table: "Tickets",
            columns: CreatedAtIdIndexColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Tickets_IssuedByUserId",
            table: "Tickets",
            column: "IssuedByUserId");

        migrationBuilder.CreateIndex(
            name: "IX_Tickets_TicketscloudOrderId_TicketscloudTicketId",
            table: "Tickets",
            columns: TicketscloudSaleIndexColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Tickets_TicketscloudTicketId",
            table: "Tickets",
            column: "TicketscloudTicketId");

        migrationBuilder.CreateIndex(
            name: "IX_Tickets_UsedByUserId",
            table: "Tickets",
            column: "UsedByUserId",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SyncRuns");

        migrationBuilder.DropTable(
            name: "Tickets");

        migrationBuilder.DropTable(
            name: "TicketBatches");
    }
}
