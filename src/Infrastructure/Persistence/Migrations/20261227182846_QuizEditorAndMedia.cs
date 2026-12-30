using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class QuizEditorAndMedia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "media_assets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    object_key = table.Column<string>(type: "text", nullable: false),
                    hash = table.Column<string>(type: "text", nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    unused_since = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    deleting = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_media_assets", x => x.id);
                    table.ForeignKey(
                        name: "fk_media_assets_asp_net_users_owner_id",
                        column: x => x.owner_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "quiz_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    quiz_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    published_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    visibility = table.Column<string>(type: "text", nullable: false),
                    allow_copy = table.Column<bool>(type: "boolean", nullable: false),
                    category_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    question_count = table.Column<int>(type: "integer", nullable: false),
                    max_points = table.Column<long>(type: "bigint", nullable: false),
                    duration_seconds = table.Column<long>(type: "bigint", nullable: true),
                    cover_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payload = table.Column<string>(type: "jsonb", nullable: true),
                    retained = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quiz_versions", x => x.id);
                    table.ForeignKey(
                        name: "fk_quiz_versions_quizzes_quiz_id",
                        column: x => x.quiz_id,
                        principalTable: "quizzes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "quiz_workspaces",
                columns: table => new
                {
                    quiz_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    draft = table.Column<string>(type: "jsonb", nullable: true),
                    question_count = table.Column<int>(type: "integer", nullable: false),
                    published_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_title = table.Column<string>(type: "text", nullable: true),
                    source_author = table.Column<string>(type: "text", nullable: true),
                    needs_moderation = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quiz_workspaces", x => x.quiz_id);
                    table.ForeignKey(
                        name: "fk_quiz_workspaces_quizzes_quiz_id",
                        column: x => x.quiz_id,
                        principalTable: "quizzes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "storage_usage",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    reads = table.Column<long>(type: "bigint", nullable: false),
                    writes = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_storage_usage", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "media_links",
                columns: table => new
                {
                    quiz_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_media_links", x => new { x.quiz_id, x.document_id, x.asset_id });
                    table.ForeignKey(
                        name: "fk_media_links_media_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "media_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_media_links_quizzes_quiz_id",
                        column: x => x.quiz_id,
                        principalTable: "quizzes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_media_assets_object_key",
                table: "media_assets",
                column: "object_key");

            migrationBuilder.CreateIndex(
                name: "ix_media_assets_owner_id_hash",
                table: "media_assets",
                columns: new[] { "owner_id", "hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_media_assets_unused_since",
                table: "media_assets",
                column: "unused_since");

            migrationBuilder.CreateIndex(
                name: "ix_media_links_asset_id",
                table: "media_links",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_quiz_versions_category_ids",
                table: "quiz_versions",
                column: "category_ids")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_quiz_versions_quiz_id_published_at",
                table: "quiz_versions",
                columns: new[] { "quiz_id", "published_at" });

            migrationBuilder.CreateIndex(
                name: "ix_quiz_workspaces_published_id",
                table: "quiz_workspaces",
                column: "published_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_quiz_workspaces_source_id",
                table: "quiz_workspaces",
                column: "source_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "media_links");

            migrationBuilder.DropTable(
                name: "quiz_versions");

            migrationBuilder.DropTable(
                name: "quiz_workspaces");

            migrationBuilder.DropTable(
                name: "storage_usage");

            migrationBuilder.DropTable(
                name: "media_assets");
        }
    }
}
