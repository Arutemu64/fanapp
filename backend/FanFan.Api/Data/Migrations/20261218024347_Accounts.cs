using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class Accounts : Migration
{
    private static readonly string[] SystemUserColumns =
        ["Id", "AvatarSeed", "CreatedAt", "Email", "HashedPassword", "Number", "ReceiveTelegramNotifications", "Role", "UpdatedAt", "Username"];

    private static readonly string[] BotUserColumns =
        ["Id", "AvatarSeed", "CreatedAt", "Email", "HashedPassword", "Number", "Role", "UpdatedAt", "Username"];

    private static readonly string[] BotPermissionColumns =
        ["Id", "CreatedAt", "Permission", "UserId"];

    private static readonly string[] ProviderSubjectIndexColumns = ["Provider", "Subject"];
    private static readonly string[] UserProviderIndexColumns = ["UserId", "Provider"];
    private static readonly string[] UserPermissionIndexColumns = ["UserId", "Permission"];
    private static readonly string[] CreatedAtIdIndexColumns = ["CreatedAt", "Id"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AuthCodes",
            columns: table => new
            {
                Purpose = table.Column<string>(type: "text", nullable: false),
                Subject = table.Column<string>(type: "text", nullable: false),
                CodeHash = table.Column<string>(type: "text", nullable: false),
                Value = table.Column<string>(type: "text", nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuthCodes", x => new { x.Purpose, x.Subject });
            });

        migrationBuilder.CreateTable(
            name: "Cooldowns",
            columns: table => new
            {
                Key = table.Column<string>(type: "text", nullable: false),
                Token = table.Column<string>(type: "text", nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Cooldowns", x => x.Key);
            });

        migrationBuilder.CreateTable(
            name: "DataProtectionKeys",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                FriendlyName = table.Column<string>(type: "text", nullable: true),
                Xml = table.Column<string>(type: "text", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RateLimits",
            columns: table => new
            {
                Key = table.Column<string>(type: "text", nullable: false),
                Hits = table.Column<int>(type: "integer", nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RateLimits", x => x.Key);
                table.CheckConstraint("CK_RateLimits_Hits_NonNegative", "\"Hits\" >= 0");
            });

        migrationBuilder.CreateTable(
            name: "Users",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Username = table.Column<string>(type: "text", nullable: false),
                HashedPassword = table.Column<string>(type: "text", nullable: true),
                Email = table.Column<string>(type: "text", nullable: true),
                AvatarSeed = table.Column<string>(type: "text", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                ReceiveAllAnnouncements = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                ReceiveTelegramNotifications = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                ReceiveVkNotifications = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                Role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "visitor"),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Users", x => x.Id);
                table.CheckConstraint("CK_Users_Role", "\"Role\" IN ('visitor', 'participant', 'volunteer', 'organizer')");
            });

        migrationBuilder.CreateTable(
            name: "AuthSessions",
            columns: table => new
            {
                TokenHash = table.Column<string>(type: "text", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuthSessions", x => x.TokenHash);
                table.ForeignKey(
                    name: "FK_AuthSessions_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SocialIdentities",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Subject = table.Column<string>(type: "text", nullable: false),
                ProviderUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SocialIdentities", x => x.Id);
                table.CheckConstraint("CK_SocialIdentities_Provider", "\"Provider\" IN ('telegram', 'vk')");
                table.ForeignKey(
                    name: "FK_SocialIdentities_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "UserPermissions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Permission = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserPermissions", x => x.Id);
                table.CheckConstraint("CK_UserPermissions_Permission", "\"Permission\" IN ('*', 'schedule:manage', 'schedule:setup', 'notifications:send', 'settings:manage', 'tickets:manage', 'sync:run', 'demo:seed', 'feedback:read', 'voting:manage', 'users:read', 'users:manage', 'quest:award', 'quest:manage')");
                table.ForeignKey(
                    name: "FK_UserPermissions_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "Users",
            columns: SystemUserColumns,
            values: new object[] { new Guid("00000000-0000-0000-0000-000000000000"), "system", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, null, 0, true, "organizer", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "system" });

        migrationBuilder.InsertData(
            table: "Users",
            columns: BotUserColumns,
            values: new object[] { new Guid("00000000-0000-0000-0000-000000000001"), "festengine", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, null, 1, "organizer", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "festengine-bot" });

        migrationBuilder.InsertData(
            table: "UserPermissions",
            columns: BotPermissionColumns,
            values: new object[] { new Guid("00000000-0000-0000-0000-000000000002"), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "schedule:manage", new Guid("00000000-0000-0000-0000-000000000001") });

        migrationBuilder.CreateIndex(
            name: "IX_AuthCodes_ExpiresAt",
            table: "AuthCodes",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_AuthSessions_ExpiresAt",
            table: "AuthSessions",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_AuthSessions_UserId",
            table: "AuthSessions",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_Cooldowns_ExpiresAt",
            table: "Cooldowns",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_RateLimits_ExpiresAt",
            table: "RateLimits",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "IX_SocialIdentities_Provider_Subject",
            table: "SocialIdentities",
            columns: ProviderSubjectIndexColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SocialIdentities_UserId_Provider",
            table: "SocialIdentities",
            columns: UserProviderIndexColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_UserPermissions_Permission",
            table: "UserPermissions",
            column: "Permission");

        migrationBuilder.CreateIndex(
            name: "IX_UserPermissions_UserId_Permission",
            table: "UserPermissions",
            columns: UserPermissionIndexColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Users_CreatedAt_Id",
            table: "Users",
            columns: CreatedAtIdIndexColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Users_Email",
            table: "Users",
            column: "Email",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Users_Number",
            table: "Users",
            column: "Number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Users_Role",
            table: "Users",
            column: "Role");

        migrationBuilder.Sql("CREATE UNIQUE INDEX \"IX_Users_Username_Lower\" ON \"Users\" (lower(\"Username\"));");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX IF EXISTS \"IX_Users_Username_Lower\";");

        migrationBuilder.DropTable(
            name: "AuthCodes");

        migrationBuilder.DropTable(
            name: "AuthSessions");

        migrationBuilder.DropTable(
            name: "Cooldowns");

        migrationBuilder.DropTable(
            name: "DataProtectionKeys");

        migrationBuilder.DropTable(
            name: "RateLimits");

        migrationBuilder.DropTable(
            name: "SocialIdentities");

        migrationBuilder.DropTable(
            name: "UserPermissions");

        migrationBuilder.DropTable(
            name: "Users");
    }
}
