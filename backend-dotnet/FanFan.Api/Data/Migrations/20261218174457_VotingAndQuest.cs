using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FanFan.Api.Data.Migrations;

/// <inheritdoc />
public partial class VotingAndQuest : Migration
{
    private static readonly string[] IdNominationColumns = ["Id", "NominationId"];
    private static readonly string[] UserCreatedAtColumns = ["UserId", "CreatedAt"];
    private static readonly bool[] UserCreatedAtDescending = [false, true];
    private static readonly string[] ParticipantNominationColumns = ["ParticipantId", "NominationId"];
    private static readonly string[] UserNominationColumns = ["UserId", "NominationId"];
    private static readonly string[] UserParticipantColumns = ["UserId", "ParticipantId"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Nominations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Cosplay2Id = table.Column<int>(type: "integer", nullable: false),
                Code = table.Column<string>(type: "text", nullable: false),
                Title = table.Column<string>(type: "text", nullable: false),
                IsVotable = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                WorksUrl = table.Column<string>(type: "text", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Nominations", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "QuestAwards",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Amount = table.Column<int>(type: "integer", nullable: false),
                Message = table.Column<string>(type: "text", nullable: false),
                AwardedBy = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CancelledBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_QuestAwards", x => x.Id);
                table.CheckConstraint("CK_QuestAwards_Amount_Positive", "\"Amount\" > 0");
                table.ForeignKey(
                    name: "FK_QuestAwards_Users_AwardedBy",
                    column: x => x.AwardedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_QuestAwards_Users_CancelledBy",
                    column: x => x.CancelledBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_QuestAwards_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Participants",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Cosplay2Id = table.Column<int>(type: "integer", nullable: false),
                Title = table.Column<string>(type: "text", nullable: false),
                VotingNumber = table.Column<int>(type: "integer", nullable: true),
                NominationId = table.Column<Guid>(type: "uuid", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Participants", x => x.Id);
                table.UniqueConstraint("AK_Participants_Id_NominationId", x => new { x.Id, x.NominationId });
                table.ForeignKey(
                    name: "FK_Participants_Nominations_NominationId",
                    column: x => x.NominationId,
                    principalTable: "Nominations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Votes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                ParticipantId = table.Column<Guid>(type: "uuid", nullable: false),
                NominationId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Votes", x => x.Id);
                table.ForeignKey(
                    name: "FK_Votes_Nominations_NominationId",
                    column: x => x.NominationId,
                    principalTable: "Nominations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Votes_Participant_Nomination",
                    columns: x => new { x.ParticipantId, x.NominationId },
                    principalTable: "Participants",
                    principalColumns: IdNominationColumns,
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Votes_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Nominations_Cosplay2Id",
            table: "Nominations",
            column: "Cosplay2Id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Participants_Cosplay2Id",
            table: "Participants",
            column: "Cosplay2Id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Participants_Id_NominationId",
            table: "Participants",
            columns: IdNominationColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Participants_NominationId",
            table: "Participants",
            column: "NominationId");

        migrationBuilder.CreateIndex(
            name: "IX_QuestAwards_AwardedBy",
            table: "QuestAwards",
            column: "AwardedBy");

        migrationBuilder.CreateIndex(
            name: "IX_QuestAwards_CancelledBy",
            table: "QuestAwards",
            column: "CancelledBy");

        migrationBuilder.CreateIndex(
            name: "IX_QuestAwards_UserId_Active",
            table: "QuestAwards",
            column: "UserId",
            filter: "\"CancelledAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_QuestAwards_UserId_CreatedAt",
            table: "QuestAwards",
            columns: UserCreatedAtColumns,
            descending: UserCreatedAtDescending);

        migrationBuilder.CreateIndex(
            name: "IX_Votes_NominationId",
            table: "Votes",
            column: "NominationId");

        migrationBuilder.CreateIndex(
            name: "IX_Votes_ParticipantId",
            table: "Votes",
            column: "ParticipantId");

        migrationBuilder.CreateIndex(
            name: "IX_Votes_ParticipantId_NominationId",
            table: "Votes",
            columns: ParticipantNominationColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Votes_UserId_NominationId",
            table: "Votes",
            columns: UserNominationColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Votes_UserId_ParticipantId",
            table: "Votes",
            columns: UserParticipantColumns,
            unique: true);

        migrationBuilder.Sql("""
            ALTER TABLE "Nominations"
                ADD CONSTRAINT "UQ_Nominations_Code" UNIQUE ("Code") DEFERRABLE,
                ADD CONSTRAINT "UQ_Nominations_Title" UNIQUE ("Title") DEFERRABLE;
            ALTER TABLE "Participants"
                ADD CONSTRAINT "UQ_Participants_NominationId_VotingNumber"
                    UNIQUE ("NominationId", "VotingNumber") DEFERRABLE;
            ALTER TABLE "Votes" DROP CONSTRAINT "FK_Votes_Participant_Nomination";
            ALTER TABLE "Votes"
                ADD CONSTRAINT "FK_Votes_Participant_Nomination"
                    FOREIGN KEY ("ParticipantId", "NominationId")
                    REFERENCES "Participants" ("Id", "NominationId")
                    ON UPDATE CASCADE ON DELETE CASCADE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "QuestAwards");

        migrationBuilder.DropTable(
            name: "Votes");

        migrationBuilder.DropTable(
            name: "Participants");

        migrationBuilder.DropTable(
            name: "Nominations");
    }
}
