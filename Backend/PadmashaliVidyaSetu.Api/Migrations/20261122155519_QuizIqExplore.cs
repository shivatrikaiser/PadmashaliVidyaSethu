using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PadmashaliVidyaSetu.Api.Migrations
{
    /// <inheritdoc />
    public partial class QuizIqExplore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsQuiz",
                table: "PVS_Events",
                type: "bit",
                nullable: false,
                defaultValue: false)
                .Annotation("Relational:DefaultConstraintName", "PVS_DF_Events_IsQuiz");

            migrationBuilder.AddColumn<TimeOnly>(
                name: "QuizEndTime",
                table: "PVS_Events",
                type: "time(0)",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "QuizStartTime",
                table: "PVS_Events",
                type: "time(0)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "QuizContestCode",
                table: "PVS_EventGroups",
                type: "varchar(40)",
                unicode: false,
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PVS_IqExploreLinks",
                columns: table => new
                {
                    RegistrationId = table.Column<string>(type: "char(11)", unicode: false, fixedLength: true, maxLength: 11, nullable: false),
                    MobileNumber = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    IqExploreUserId = table.Column<int>(type: "int", nullable: false),
                    IqExploreUserCode = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    CreatedInIqExplore = table.Column<bool>(type: "bit", nullable: false),
                    LinkedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()")
                        .Annotation("Relational:DefaultConstraintName", "PVS_DF_IqExploreLinks_CreatedDate"),
                    ModifiedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ModifiedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true)
                        .Annotation("Relational:DefaultConstraintName", "PVS_DF_IqExploreLinks_IsActive")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PVS_PK_IqExploreLinks", x => x.RegistrationId);
                    table.ForeignKey(
                        name: "PVS_FK_IqExploreLinks_Members_RegistrationId",
                        column: x => x.RegistrationId,
                        principalTable: "PVS_Members",
                        principalColumn: "RegistrationId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "PVS_CK_Events_QuizTimes",
                table: "PVS_Events",
                sql: "([IsQuiz] = 0 AND [QuizStartTime] IS NULL AND [QuizEndTime] IS NULL) OR ([IsQuiz] = 1 AND [QuizStartTime] < [QuizEndTime])");

            migrationBuilder.CreateIndex(
                name: "PVS_IX_IqExploreLinks_IqExploreUserId",
                table: "PVS_IqExploreLinks",
                column: "IqExploreUserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "PVS_IX_IqExploreLinks_MobileNumber",
                table: "PVS_IqExploreLinks",
                column: "MobileNumber",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PVS_IqExploreLinks");

            migrationBuilder.DropCheckConstraint(
                name: "PVS_CK_Events_QuizTimes",
                table: "PVS_Events");

            migrationBuilder.DropColumn(
                name: "IsQuiz",
                table: "PVS_Events")
                .Annotation("Relational:DefaultConstraintName", "PVS_DF_Events_IsQuiz");

            migrationBuilder.DropColumn(
                name: "QuizEndTime",
                table: "PVS_Events");

            migrationBuilder.DropColumn(
                name: "QuizStartTime",
                table: "PVS_Events");

            migrationBuilder.DropColumn(
                name: "QuizContestCode",
                table: "PVS_EventGroups");
        }
    }
}
