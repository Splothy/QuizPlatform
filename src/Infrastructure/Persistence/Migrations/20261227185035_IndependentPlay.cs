using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IndependentPlay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "finish_order");

            migrationBuilder.CreateTable(
                name: "participants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    quiz_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope = table.Column<Guid>(type: "uuid", nullable: false),
                    variant = table.Column<int>(type: "integer", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guest = table.Column<bool>(type: "boolean", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    private_name = table.Column<string>(type: "text", nullable: false),
                    started = table.Column<int>(type: "integer", nullable: false),
                    extra = table.Column<int>(type: "integer", nullable: false),
                    completed = table.Column<int>(type: "integer", nullable: false),
                    total_points = table.Column<long>(type: "bigint", nullable: false),
                    maximum = table.Column<long>(type: "bigint", nullable: false),
                    graded = table.Column<int>(type: "integer", nullable: false),
                    last_completion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    points = table.Column<long>(type: "bigint", nullable: false),
                    correct = table.Column<int>(type: "integer", nullable: false),
                    duration_ticks = table.Column<long>(type: "bigint", nullable: false),
                    best_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    finish_order = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_participants", x => x.id);
                    table.ForeignKey(
                        name: "fk_participants_quizzes_quiz_id",
                        column: x => x.quiz_id,
                        principalTable: "quizzes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "play_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    quiz_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    catalog = table.Column<bool>(type: "boolean", nullable: false),
                    rules = table.Column<string>(type: "jsonb", nullable: false),
                    retention_days = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    closes_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    details_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    code = table.Column<string>(type: "text", nullable: true),
                    key = table.Column<Guid>(type: "uuid", nullable: true),
                    polls = table.Column<Guid[]>(type: "uuid[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_play_runs", x => x.id);
                    table.ForeignKey(
                        name: "fk_play_runs_quiz_versions_version_id",
                        column: x => x.version_id,
                        principalTable: "quiz_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_play_runs_quizzes_quiz_id",
                        column: x => x.quiz_id,
                        principalTable: "quizzes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "polls",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    quiz_id = table.Column<Guid>(type: "uuid", nullable: false),
                    question_id = table.Column<Guid>(type: "uuid", nullable: false),
                    anonymous = table.Column<bool>(type: "boolean", nullable: false),
                    options = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    counts = table.Column<int[]>(type: "integer[]", nullable: false),
                    closes_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_polls", x => x.id);
                    table.ForeignKey(
                        name: "fk_polls_quizzes_quiz_id",
                        column: x => x.quiz_id,
                        principalTable: "quizzes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reserved_codes",
                columns: table => new
                {
                    code = table.Column<string>(type: "text", nullable: false),
                    release_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reserved_codes", x => x.code);
                });

            migrationBuilder.CreateTable(
                name: "attempts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    participant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tab_id = table.Column<Guid>(type: "uuid", nullable: false),
                    epoch = table.Column<long>(type: "bigint", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rules = table.Column<string>(type: "jsonb", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_seen = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    deadline = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    next_check = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    position = table.Column<int>(type: "integer", nullable: false),
                    question_start = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    points = table.Column<long>(type: "bigint", nullable: false),
                    correct = table.Column<int>(type: "integer", nullable: false),
                    state = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attempts", x => x.id);
                    table.ForeignKey(
                        name: "fk_attempts_participants_participant_id",
                        column: x => x.participant_id,
                        principalTable: "participants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_attempts_play_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "play_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "participations",
                columns: table => new
                {
                    poll_id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_participations", x => new { x.poll_id, x.player_id });
                    table.ForeignKey(
                        name: "fk_participations_polls_poll_id",
                        column: x => x.poll_id,
                        principalTable: "polls",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_attempts_expires_at",
                table: "attempts",
                column: "expires_at",
                filter: "expires_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_next_check",
                table: "attempts",
                column: "next_check",
                filter: "next_check IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_participant_id",
                table: "attempts",
                column: "participant_id");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_run_id",
                table: "attempts",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_scope_player_id",
                table: "attempts",
                columns: new[] { "scope", "player_id" },
                unique: true,
                filter: "finished_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_scope_player_id_request_id",
                table: "attempts",
                columns: new[] { "scope", "player_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_participants_player_id",
                table: "participants",
                column: "player_id");

            migrationBuilder.CreateIndex(
                name: "ix_participants_quiz_id_last_completion",
                table: "participants",
                columns: new[] { "quiz_id", "last_completion" });

            migrationBuilder.CreateIndex(
                name: "ix_participants_scope_player_id_variant",
                table: "participants",
                columns: new[] { "scope", "player_id", "variant" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_play_runs_closes_at",
                table: "play_runs",
                column: "closes_at");

            migrationBuilder.CreateIndex(
                name: "ix_play_runs_code",
                table: "play_runs",
                column: "code");

            migrationBuilder.CreateIndex(
                name: "ix_play_runs_key",
                table: "play_runs",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_play_runs_quiz_id",
                table: "play_runs",
                column: "quiz_id");

            migrationBuilder.CreateIndex(
                name: "ix_play_runs_version_id",
                table: "play_runs",
                column: "version_id");

            migrationBuilder.CreateIndex(
                name: "ix_polls_quiz_id",
                table: "polls",
                column: "quiz_id");

            migrationBuilder.CreateIndex(
                name: "ix_reserved_codes_release_at",
                table: "reserved_codes",
                column: "release_at");

            // Stage 3 already supports publishing. Seed the catalogue for existing publications.
            migrationBuilder.Sql("""
                WITH current_versions AS (
                    SELECT v.* FROM quiz_versions v JOIN quiz_workspaces w ON w.published_id = v.id
                ), questions AS (
                    SELECT v.id AS version_id, v.quiz_id, q FROM current_versions v
                    CROSS JOIN LATERAL jsonb_array_elements(v.payload->'questions') q
                    WHERE q->>'type' = 'poll'
                ), created AS (
                    INSERT INTO polls (id, quiz_id, question_id, anonymous, options, counts)
                    SELECT gen_random_uuid(), quiz_id, (q->>'id')::uuid, (q->>'anonymous')::boolean,
                        ARRAY(SELECT (o->>'id')::uuid FROM jsonb_array_elements(q->'options') o),
                        array_fill(0, ARRAY[jsonb_array_length(q->'options')]) FROM questions
                    RETURNING id, quiz_id
                )
                INSERT INTO play_runs(id, quiz_id, version_id, catalog, rules, retention_days, created_at, polls)
                SELECT v.id, v.quiz_id, v.id, true, jsonb_build_object('Limit', NULL,
                    'Reveal', CASE WHEN v.payload->'defaults'->>'showAnswers' = 'false' THEN 'never' ELSE 'finish' END),
                    0, v.published_at, ARRAY(SELECT c.id FROM created c WHERE c.quiz_id = v.quiz_id)
                FROM current_versions v;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attempts");

            migrationBuilder.DropTable(
                name: "participations");

            migrationBuilder.DropTable(
                name: "reserved_codes");

            migrationBuilder.DropTable(
                name: "participants");

            migrationBuilder.DropTable(
                name: "play_runs");

            migrationBuilder.DropTable(
                name: "polls");

            migrationBuilder.DropSequence(
                name: "finish_order");
        }
    }
}
