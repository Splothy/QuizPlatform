using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CompactLiveHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Leave space on new pages for HOT updates of the same seats during play.
            migrationBuilder.Sql("ALTER TABLE live_seats SET (fillfactor = 75)");

            migrationBuilder.CreateTable(
                name: "live_answer_batches",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    payload = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_live_answer_batches", x => new { x.run_id, x.position });
                    table.ForeignKey(
                        name: "fk_live_answer_batches_live_rooms_run_id",
                        column: x => x.run_id,
                        principalTable: "live_rooms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_attempts_expires_at_id",
                table: "attempts",
                columns: new[] { "expires_at", "id" },
                filter: "NOT summarized AND finished_at IS NOT NULL AND expires_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE live_seats RESET (fillfactor)");

            migrationBuilder.DropTable(
                name: "live_answer_batches");

            migrationBuilder.DropIndex(
                name: "ix_attempts_expires_at_id",
                table: "attempts");
        }
    }
}
