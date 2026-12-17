using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class Accounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE login_attempt (
                bucket text PRIMARY KEY,
                hits integer NOT NULL,
                expires timestamptz NOT NULL
            )
            """);

        migrationBuilder.CreateTable(
            name: "Account",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:IdentitySequenceOptions", "'100000', '1', '', '999999', 'False', '1'")
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                Username = table.Column<string>(type: "text", nullable: false),
                UsernameKey = table.Column<string>(type: "text", nullable: false, computedColumnSql: "lower(\"Username\")", stored: true),
                AvatarSeed = table.Column<string>(type: "text", nullable: false),
                Role = table.Column<string>(type: "text", nullable: false),
                Permissions = table.Column<string[]>(type: "text[]", nullable: false),
                Email = table.Column<string>(type: "text", nullable: true),
                PasswordHash = table.Column<string>(type: "text", nullable: true),
                ReceiveAllAnnouncements = table.Column<bool>(type: "boolean", nullable: false),
                ReceiveTelegramNotifications = table.Column<bool>(type: "boolean", nullable: false),
                ReceiveVkNotifications = table.Column<bool>(type: "boolean", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Account", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Challenge",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                Digest = table.Column<string>(type: "text", nullable: false),
                Expires = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Challenge", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "EmailCode",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                Email = table.Column<string>(type: "text", nullable: false),
                Digest = table.Column<string>(type: "text", nullable: false),
                Expires = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmailCode", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "LoginSession",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                Touched = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Expires = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LoginSession", x => x.Id);
                table.ForeignKey(
                    name: "FK_LoginSession_Account_AccountId",
                    column: x => x.AccountId,
                    principalTable: "Account",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SocialIdentity",
            columns: table => new
            {
                Provider = table.Column<string>(type: "text", nullable: false),
                Subject = table.Column<string>(type: "text", nullable: false),
                ProviderId = table.Column<long>(type: "bigint", nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SocialIdentity", x => new { x.Provider, x.Subject });
                table.ForeignKey(
                    name: "FK_SocialIdentity_Account_AccountId",
                    column: x => x.AccountId,
                    principalTable: "Account",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Account_Email",
            table: "Account",
            column: "Email",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Account_Number",
            table: "Account",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Account_UsernameKey",
            table: "Account",
            column: "UsernameKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LoginSession_AccountId",
            table: "LoginSession",
            column: "AccountId");

        migrationBuilder.CreateIndex(
            name: "IX_SocialIdentity_AccountId_Provider",
            table: "SocialIdentity",
            columns: ["AccountId", "Provider"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SocialIdentity_Provider_ProviderId",
            table: "SocialIdentity",
            columns: ["Provider", "ProviderId"],
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE login_attempt");

        migrationBuilder.DropTable(
            name: "Challenge");

        migrationBuilder.DropTable(
            name: "EmailCode");

        migrationBuilder.DropTable(
            name: "LoginSession");

        migrationBuilder.DropTable(
            name: "SocialIdentity");

        migrationBuilder.DropTable(
            name: "Account");
    }
}
