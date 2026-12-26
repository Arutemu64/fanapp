using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261226215841_TrackSyncRuns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "NewTickets",
            table: "SyncRuns",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "RevokedTickets",
            table: "SyncRuns",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Trigger",
            table: "SyncRuns",
            type: "character varying(32)",
            maxLength: 32,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "NewTickets",
            table: "SyncRuns");

        migrationBuilder.DropColumn(
            name: "RevokedTickets",
            table: "SyncRuns");

        migrationBuilder.DropColumn(
            name: "Trigger",
            table: "SyncRuns");
    }
}
