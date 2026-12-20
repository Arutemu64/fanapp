using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261219085212_DataProtectionEfCore : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "CreatedAt",
            table: "DataProtectionKeys");

        migrationBuilder.AlterColumn<string>(
            name: "Xml",
            table: "DataProtectionKeys",
            type: "text",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "text");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Xml",
            table: "DataProtectionKeys",
            type: "text",
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CreatedAt",
            table: "DataProtectionKeys",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "now()");
    }
}
