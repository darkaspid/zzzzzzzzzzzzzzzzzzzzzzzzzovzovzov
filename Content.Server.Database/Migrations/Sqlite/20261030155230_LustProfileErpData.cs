using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Content.Server.Database.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class LustProfileErpData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "anal_virginity",
                table: "profile",
                type: "TEXT",
                nullable: false,
                defaultValue: "Yes");

            migrationBuilder.AddColumn<string>(
                name: "erp",
                table: "profile",
                type: "TEXT",
                nullable: false,
                defaultValue: "Ask");

            migrationBuilder.AddColumn<string>(
                name: "virginity",
                table: "profile",
                type: "TEXT",
                nullable: false,
                defaultValue: "No");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "anal_virginity",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "erp",
                table: "profile");

            migrationBuilder.DropColumn(
                name: "virginity",
                table: "profile");
        }
    }
}
