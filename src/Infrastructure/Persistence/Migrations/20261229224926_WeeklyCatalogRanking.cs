using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WeeklyCatalogRanking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "catalog_retries",
                columns: table => new
                {
                    finish_order = table.Column<long>(type: "bigint", nullable: false),
                    participant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    points = table.Column<long>(type: "bigint", nullable: false),
                    duration_ticks = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_catalog_retries", x => x.finish_order);
                    table.ForeignKey(
                        name: "fk_catalog_retries_participants_participant_id",
                        column: x => x.participant_id,
                        principalTable: "participants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Older attempts did not store individual finish_order values. Use a stable
            // order for ties when importing the remaining recent retries.
            migrationBuilder.Sql("""
                INSERT INTO catalog_retries (finish_order, participant_id, finished_at, points, duration_ticks)
                SELECT nextval('finish_order'), p.id, a.finished_at, a.points,
                       (extract(epoch FROM (a.finished_at - a.started_at)) * 10000000)::bigint
                FROM attempts a JOIN participants p ON p.id = a.participant_id
                WHERE p.scope = p.quiz_id AND NOT p.guest AND p.maximum > 0
                  AND a.finished_at > now() - interval '168 hours' AND a.finished_at > p.best_at
                ORDER BY a.finished_at, a.id
                """);

            migrationBuilder.CreateIndex(
                name: "ix_catalog_retries_finished_at",
                table: "catalog_retries",
                column: "finished_at");

            migrationBuilder.CreateIndex(
                name: "ix_catalog_retries_participant_id",
                table: "catalog_retries",
                column: "participant_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "catalog_retries");
        }
    }
}
