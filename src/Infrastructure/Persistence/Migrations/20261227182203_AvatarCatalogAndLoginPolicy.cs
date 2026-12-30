using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AvatarCatalogAndLoginPolicy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "lockout_minutes",
                table: "platform_settings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "login_attempts",
                table: "platform_settings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "avatar_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    asset_key = table.Column<string>(type: "text", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_avatar_items", x => x.id);
                });

            migrationBuilder.InsertData(
                table: "avatar_items",
                columns: new[] { "id", "asset_key", "enabled", "kind", "name" },
                values: new object[,]
                {
                    { new Guid("64eae525-d811-4454-9c39-f3e6d3500b00"), "player", true, "character", "Гравець" },
                    { new Guid("64eae525-d811-4454-9c39-f3e6d3500b01"), "cap", true, "clothing", "Кепка" }
                });

            migrationBuilder.UpdateData(
                table: "platform_settings",
                keyColumn: "id",
                keyValue: 1,
                columns: new[] { "lockout_minutes", "login_attempts" },
                values: new object[] { 15, 5 });

            migrationBuilder.CreateIndex(
                name: "ix_avatar_items_asset_key",
                table: "avatar_items",
                column: "asset_key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "avatar_items");

            migrationBuilder.DropColumn(
                name: "lockout_minutes",
                table: "platform_settings");

            migrationBuilder.DropColumn(
                name: "login_attempts",
                table: "platform_settings");
        }
    }
}
