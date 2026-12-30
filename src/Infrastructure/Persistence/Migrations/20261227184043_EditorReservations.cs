using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EditorReservations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "display_title",
                table: "quiz_workspaces",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "uploading",
                table: "media_assets",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "display_title",
                table: "quiz_workspaces");

            migrationBuilder.DropColumn(
                name: "uploading",
                table: "media_assets");
        }
    }
}
