using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ParticipantResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "late_attempt_id",
                table: "participants",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "late_finished_at",
                table: "participants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "late_points",
                table: "participants",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "live_average_ms",
                table: "participants",
                type: "bigint",
                nullable: true);

            // Reconstruct existing summaries only where the original measurements still exist.
            migrationBuilder.Sql("""
                UPDATE participants p
                SET live_average_ms = s.timed_ms / s.timed_count
                FROM live_seats s
                WHERE p.scope = s.run_id AND p.player_id = s.player_id
                  AND p.live_place IS NOT NULL AND s.timed_count > 0;

                UPDATE participants p
                SET late_attempt_id = a.id, late_finished_at = a.finished_at, late_points = a.points
                FROM attempts a
                WHERE p.id = a.participant_id AND a.finished_at >= a.expires_at;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_participants_late_attempt_id",
                table: "participants",
                column: "late_attempt_id",
                unique: true,
                filter: "late_attempt_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_participants_late_attempt_id",
                table: "participants");

            migrationBuilder.DropColumn(
                name: "late_attempt_id",
                table: "participants");

            migrationBuilder.DropColumn(
                name: "late_finished_at",
                table: "participants");

            migrationBuilder.DropColumn(
                name: "late_points",
                table: "participants");

            migrationBuilder.DropColumn(
                name: "live_average_ms",
                table: "participants");
        }
    }
}
