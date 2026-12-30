using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class QuizQuestionCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "question_types",
                table: "quiz_workspaces",
                type: "jsonb",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE quiz_workspaces w SET question_types = (
                    SELECT coalesce(jsonb_object_agg(kind, n), '{}'::jsonb) FROM (
                        SELECT CASE WHEN q->>'type' IN ('single','multiple','boolean','text','order','matching','poll')
                            THEN q->>'type' ELSE 'unfinished' END AS kind, count(*) AS n
                        FROM jsonb_array_elements(coalesce(w.draft,
                            (SELECT payload FROM quiz_versions WHERE id = w.published_id))->'questions') q
                        GROUP BY 1
                    ) counts
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "question_types",
                table: "quiz_workspaces");
        }
    }
}
