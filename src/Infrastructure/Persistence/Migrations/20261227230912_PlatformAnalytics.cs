using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlatformAnalytics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "audience",
                table: "play_runs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "cancelled",
                table: "play_runs",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "host_losses",
                table: "play_runs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "live_started_at",
                table: "play_runs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "peak_players",
                table: "play_runs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "reconnects",
                table: "play_runs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly[]>(
                name: "active_days",
                table: "participants",
                type: "date[]",
                nullable: false,
                defaultValueSql: "'{}'::date[]");

            migrationBuilder.AddColumn<bool>(
                name: "has_connected",
                table: "live_seats",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "repeat",
                table: "attempts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "summarized",
                table: "attempts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "registered_at",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "registration_method",
                table: "AspNetUsers",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "daily_statistics",
                columns: table => new
                {
                    quiz_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    completed = table.Column<long>(type: "bigint", nullable: false),
                    live = table.Column<long>(type: "bigint", nullable: false),
                    repeats = table.Column<long>(type: "bigint", nullable: false),
                    graded = table.Column<long>(type: "bigint", nullable: false),
                    score_sum = table.Column<double>(type: "double precision", nullable: false),
                    seconds = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_daily_statistics", x => new { x.day, x.quiz_id });
                    table.ForeignKey(
                        name: "fk_daily_statistics_quizzes_quiz_id",
                        column: x => x.quiz_id,
                        principalTable: "quizzes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Only recover dates supported by retained attempt details. Older profile dates are unknown.
            migrationBuilder.Sql("""
                UPDATE participants p SET active_days = days.values
                FROM (SELECT participant_id, array_agg(DISTINCT (started_at AT TIME ZONE 'UTC')::date
                      ORDER BY (started_at AT TIME ZONE 'UTC')::date) AS values
                      FROM attempts GROUP BY participant_id) days
                WHERE p.id = days.participant_id;

                UPDATE attempts a SET repeat = true
                FROM (SELECT a.id, p.started, row_number() OVER
                     (PARTITION BY participant_id ORDER BY started_at DESC, a.id DESC) AS reverse_number
                     FROM attempts a JOIN participants p ON a.participant_id = p.id WHERE p.started > 1) numbered
                WHERE a.id = numbered.id AND numbered.reverse_number < numbered.started;

                UPDATE live_seats SET has_connected = true WHERE connection IS NOT NULL;
                UPDATE play_runs r SET live_started_at = l.started_at,
                    cancelled = CASE WHEN l.ended_at IS NOT NULL THEN l.reason IS NOT NULL END,
                    audience = CASE WHEN l.ended_at IS NOT NULL THEN
                        (SELECT count(*)::int FROM live_seats s WHERE s.run_id = l.id AND s.attempt_id IS NOT NULL) END
                FROM live_rooms l WHERE r.id = l.id;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_play_runs_live_started_at",
                table: "play_runs",
                column: "live_started_at",
                filter: "live_started_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_participants_active_days",
                table: "participants",
                column: "active_days")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_started_at_id",
                table: "attempts",
                columns: new[] { "started_at", "id" },
                filter: "NOT summarized");

            migrationBuilder.CreateIndex(
                name: "ix_asp_net_users_registered_at",
                table: "AspNetUsers",
                column: "registered_at",
                filter: "registered_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_daily_statistics_quiz_id",
                table: "daily_statistics",
                column: "quiz_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "daily_statistics");

            migrationBuilder.DropIndex(
                name: "ix_play_runs_live_started_at",
                table: "play_runs");

            migrationBuilder.DropIndex(
                name: "ix_participants_active_days",
                table: "participants");

            migrationBuilder.DropIndex(
                name: "ix_attempts_started_at_id",
                table: "attempts");

            migrationBuilder.DropIndex(
                name: "ix_asp_net_users_registered_at",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "audience",
                table: "play_runs");

            migrationBuilder.DropColumn(
                name: "cancelled",
                table: "play_runs");

            migrationBuilder.DropColumn(
                name: "host_losses",
                table: "play_runs");

            migrationBuilder.DropColumn(
                name: "live_started_at",
                table: "play_runs");

            migrationBuilder.DropColumn(
                name: "peak_players",
                table: "play_runs");

            migrationBuilder.DropColumn(
                name: "reconnects",
                table: "play_runs");

            migrationBuilder.DropColumn(
                name: "active_days",
                table: "participants");

            migrationBuilder.DropColumn(
                name: "has_connected",
                table: "live_seats");

            migrationBuilder.DropColumn(
                name: "repeat",
                table: "attempts");

            migrationBuilder.DropColumn(
                name: "summarized",
                table: "attempts");

            migrationBuilder.DropColumn(
                name: "registered_at",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "registration_method",
                table: "AspNetUsers");
        }
    }
}
