using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TechnicalMonitoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "technical_statistics",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    requests = table.Column<long>(type: "bigint", nullable: false),
                    client_errors = table.Column<long>(type: "bigint", nullable: false),
                    server_errors = table.Column<long>(type: "bigint", nullable: false),
                    total_milliseconds = table.Column<double>(type: "double precision", nullable: false),
                    max_milliseconds = table.Column<double>(type: "double precision", nullable: false),
                    emails = table.Column<long>(type: "bigint", nullable: false),
                    cleanup_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cleanup_mode = table.Column<string>(type: "text", nullable: true),
                    processed = table.Column<int>(type: "integer", nullable: false),
                    deferred = table.Column<bool>(type: "boolean", nullable: false),
                    cleanup_milliseconds = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_technical_statistics", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_technical_statistics_day",
                table: "technical_statistics",
                column: "day");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "technical_statistics");
        }
    }
}
