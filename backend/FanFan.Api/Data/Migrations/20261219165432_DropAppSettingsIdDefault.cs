using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261219165432_DropAppSettingsIdDefault : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<int>(
            name: "id",
            table: "app_settings",
            type: "integer",
            nullable: false,
            oldClrType: typeof(int),
            oldType: "integer",
            oldDefaultValue: 1);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<int>(
            name: "id",
            table: "app_settings",
            type: "integer",
            nullable: false,
            defaultValue: 1,
            oldClrType: typeof(int),
            oldType: "integer");
    }
}
