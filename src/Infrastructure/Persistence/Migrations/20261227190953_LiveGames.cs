using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LiveGames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "live",
                table: "play_runs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "live_place",
                table: "participants",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "live_wrong",
                table: "participants",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "live_rooms",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    host_id = table.Column<Guid>(type: "uuid", nullable: false),
                    host_device = table.Column<Guid>(type: "uuid", nullable: false),
                    host_connection = table.Column<string>(type: "text", nullable: true),
                    individual = table.Column<bool>(type: "boolean", nullable: false),
                    late_join = table.Column<bool>(type: "boolean", nullable: false),
                    top_five = table.Column<bool>(type: "boolean", nullable: false),
                    capacity = table.Column<int>(type: "integer", nullable: false),
                    phase = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    layout = table.Column<string>(type: "jsonb", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    opened_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    deadline = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    paused_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    empty_since = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    host_left = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    next_check = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ended_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_live_rooms", x => x.id);
                    table.ForeignKey(
                        name: "fk_live_rooms_play_runs_id",
                        column: x => x.id,
                        principalTable: "play_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "live_seats",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guest = table.Column<bool>(type: "boolean", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    private_name = table.Column<string>(type: "text", nullable: false),
                    avatar = table.Column<string[]>(type: "text[]", nullable: false),
                    connection = table.Column<string>(type: "text", nullable: true),
                    left_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    joined_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    first_question = table.Column<int>(type: "integer", nullable: false),
                    removed = table.Column<bool>(type: "boolean", nullable: false),
                    blocked = table.Column<bool>(type: "boolean", nullable: false),
                    excluded = table.Column<bool>(type: "boolean", nullable: false),
                    points = table.Column<long>(type: "bigint", nullable: false),
                    correct = table.Column<int>(type: "integer", nullable: false),
                    wrong = table.Column<int>(type: "integer", nullable: false),
                    timed_ms = table.Column<long>(type: "bigint", nullable: false),
                    timed_count = table.Column<int>(type: "integer", nullable: false),
                    reached_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    pending = table.Column<string>(type: "jsonb", nullable: true),
                    history = table.Column<string>(type: "jsonb", nullable: false),
                    attempt_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_live_seats", x => x.id);
                    table.ForeignKey(
                        name: "fk_live_seats_live_rooms_run_id",
                        column: x => x.run_id,
                        principalTable: "live_rooms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_live_rooms_host_id",
                table: "live_rooms",
                column: "host_id",
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_live_rooms_next_check",
                table: "live_rooms",
                column: "next_check",
                filter: "next_check IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_live_seats_player_id",
                table: "live_seats",
                column: "player_id");

            migrationBuilder.CreateIndex(
                name: "ix_live_seats_run_id_player_id",
                table: "live_seats",
                columns: new[] { "run_id", "player_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "live_seats");

            migrationBuilder.DropTable(
                name: "live_rooms");

            migrationBuilder.DropColumn(
                name: "live",
                table: "play_runs");

            migrationBuilder.DropColumn(
                name: "live_place",
                table: "participants");

            migrationBuilder.DropColumn(
                name: "live_wrong",
                table: "participants");
        }
    }
}
