using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PartitionLiveAnswers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_live_answer_batches",
                table: "live_answer_batches");

            migrationBuilder.AddColumn<int>(
                name: "part",
                table: "live_answer_batches",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddPrimaryKey(
                name: "pk_live_answer_batches",
                table: "live_answer_batches",
                columns: new[] { "run_id", "part", "position" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM live_answer_batches WHERE part <> 0) THEN
                        RAISE EXCEPTION 'Finish or cancel partitioned live games before rollback';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropPrimaryKey(
                name: "pk_live_answer_batches",
                table: "live_answer_batches");

            migrationBuilder.DropColumn(
                name: "part",
                table: "live_answer_batches");

            migrationBuilder.AddPrimaryKey(
                name: "pk_live_answer_batches",
                table: "live_answer_batches",
                columns: new[] { "run_id", "position" });
        }
    }
}
