using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class QuizNoticeCleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "quiz_id",
                table: "notices",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_notices_quiz_id",
                table: "notices",
                column: "quiz_id");

            migrationBuilder.AddForeignKey(
                name: "fk_notices_quizzes_quiz_id",
                table: "notices",
                column: "quiz_id",
                principalTable: "quizzes",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_notices_quizzes_quiz_id",
                table: "notices");

            migrationBuilder.DropIndex(
                name: "ix_notices_quiz_id",
                table: "notices");

            migrationBuilder.DropColumn(
                name: "quiz_id",
                table: "notices");
        }
    }
}
