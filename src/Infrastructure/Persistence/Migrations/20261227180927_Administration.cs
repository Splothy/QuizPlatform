using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Administration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "deleted_at",
                table: "quizzes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "deleted_with_owner",
                table: "quizzes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_blocked",
                table: "quizzes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_hidden",
                table: "quizzes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "review_requested_at",
                table: "quizzes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "size_bytes",
                table: "quiz_images",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "block_quizzes",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "player_limit",
                table: "AspNetUsers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "question_limit",
                table: "AspNetUsers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "quiz_limit",
                table: "AspNetUsers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "storage_mb",
                table: "AspNetUsers",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "audit_entries",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    action = table.Column<string>(type: "text", nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: true),
                    details = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_entries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "category_proposals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    normalized_name = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: true),
                    reviewed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_category_proposals", x => x.id);
                    table.ForeignKey(
                        name: "fk_category_proposals_asp_net_users_author_id",
                        column: x => x.author_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "platform_settings",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    quiz_limit = table.Column<int>(type: "integer", nullable: false),
                    question_limit = table.Column<int>(type: "integer", nullable: false),
                    storage_mb = table.Column<int>(type: "integer", nullable: false),
                    player_limit = table.Column<int>(type: "integer", nullable: false),
                    max_admin_quizzes = table.Column<int>(type: "integer", nullable: false),
                    max_admin_questions = table.Column<int>(type: "integer", nullable: false),
                    max_admin_storage_mb = table.Column<int>(type: "integer", nullable: false),
                    max_admin_players = table.Column<int>(type: "integer", nullable: false),
                    concurrent_games = table.Column<int>(type: "integer", nullable: false),
                    invitation_days = table.Column<int>(type: "integer", nullable: false),
                    detail_retention_days = table.Column<int>(type: "integer", nullable: false),
                    registration_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    maintenance = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_platform_settings", x => x.id);
                    table.CheckConstraint("ck_single_settings", "id = 1");
                });

            migrationBuilder.Sql("""
                INSERT INTO categories (id, name, created_at)
                SELECT gen_random_uuid(), seed.name, now()
                FROM (VALUES ('Інше'), ('Математика'), ('Історія'), ('Географія'), ('Веброзробка')) AS seed(name)
                WHERE NOT EXISTS (SELECT 1 FROM categories c WHERE lower(trim(c.name)) = lower(seed.name))
                ON CONFLICT (name) DO NOTHING;
                """);

            migrationBuilder.InsertData(
                table: "platform_settings",
                columns: new[] { "id", "concurrent_games", "detail_retention_days", "invitation_days", "maintenance", "max_admin_players", "max_admin_questions", "max_admin_quizzes", "max_admin_storage_mb", "player_limit", "question_limit", "quiz_limit", "registration_enabled", "storage_mb" },
                values: new object[] { 1, 5, 30, 30, false, 100, 100, 20, 50, 50, 50, 5, true, 10 });

            migrationBuilder.CreateIndex(
                name: "ix_quizzes_deleted_at",
                table: "quizzes",
                column: "deleted_at",
                filter: "deleted_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_asp_net_users_deleted_at",
                table: "AspNetUsers",
                column: "deleted_at",
                filter: "deleted_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_audit_entries_actor_id_created_at",
                table: "audit_entries",
                columns: new[] { "actor_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_entries_created_at",
                table: "audit_entries",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_audit_entries_target_id",
                table: "audit_entries",
                column: "target_id");

            migrationBuilder.CreateIndex(
                name: "ix_category_proposals_author_id_normalized_name",
                table: "category_proposals",
                columns: new[] { "author_id", "normalized_name" },
                unique: true,
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ix_category_proposals_status_created_at",
                table: "category_proposals",
                columns: new[] { "status", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_entries");

            migrationBuilder.DropTable(
                name: "category_proposals");

            migrationBuilder.DropTable(
                name: "platform_settings");

            migrationBuilder.DropIndex(
                name: "ix_quizzes_deleted_at",
                table: "quizzes");

            migrationBuilder.DropIndex(
                name: "ix_asp_net_users_deleted_at",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "deleted_at",
                table: "quizzes");

            migrationBuilder.DropColumn(
                name: "deleted_with_owner",
                table: "quizzes");

            migrationBuilder.DropColumn(
                name: "is_blocked",
                table: "quizzes");

            migrationBuilder.DropColumn(
                name: "is_hidden",
                table: "quizzes");

            migrationBuilder.DropColumn(
                name: "review_requested_at",
                table: "quizzes");

            migrationBuilder.DropColumn(
                name: "size_bytes",
                table: "quiz_images");

            migrationBuilder.DropColumn(
                name: "block_quizzes",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "player_limit",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "question_limit",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "quiz_limit",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "storage_mb",
                table: "AspNetUsers");
        }
    }
}
