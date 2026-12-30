using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AdaptiveCleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "delete_lease_until",
                table: "media_assets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "cleanup_leases",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    owner = table.Column<Guid>(type: "uuid", nullable: true),
                    until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cleanup_leases", x => x.id);
                });

            migrationBuilder.InsertData(
                table: "cleanup_leases",
                columns: new[] { "id", "owner", "until" },
                values: new object[] { 1, null, null });

            migrationBuilder.CreateIndex(
                name: "ix_quiz_versions_published_at",
                table: "quiz_versions",
                column: "published_at",
                filter: "retained");

            migrationBuilder.CreateIndex(
                name: "ix_play_runs_details_until",
                table: "play_runs",
                column: "details_until",
                filter: "live AND details_until IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_live_rooms_ended_at",
                table: "live_rooms",
                column: "ended_at",
                filter: "ended_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cleanup_leases");

            migrationBuilder.DropIndex(
                name: "ix_quiz_versions_published_at",
                table: "quiz_versions");

            migrationBuilder.DropIndex(
                name: "ix_play_runs_details_until",
                table: "play_runs");

            migrationBuilder.DropIndex(
                name: "ix_live_rooms_ended_at",
                table: "live_rooms");

            migrationBuilder.DropColumn(
                name: "delete_lease_until",
                table: "media_assets");
        }
    }
}
