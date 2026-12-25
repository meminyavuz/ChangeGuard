using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChangeGuard.CatalogService.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSchemaImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ImportedAs",
                table: "Assets",
                type: "character varying(127)",
                maxLength: 127,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImportedFrom",
                table: "Assets",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddColumn<string[]>(
                name: "Columns",
                table: "AssetDependencies",
                type: "text[]",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ImportedFromDatabase",
                table: "AssetDependencies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "AssetColumns",
                columns: table => new
                {
                    AssetId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    DataType = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetColumns", x => new { x.AssetId, x.Name });
                    table.ForeignKey(
                        name: "FK_AssetColumns_Assets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Assets_ImportedFrom_ImportedAs",
                table: "Assets",
                columns: new[] { "ImportedFrom", "ImportedAs" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssetColumns");

            migrationBuilder.DropIndex(
                name: "IX_Assets_ImportedFrom_ImportedAs",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "ImportedAs",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "ImportedFrom",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "Columns",
                table: "AssetDependencies");

            migrationBuilder.DropColumn(
                name: "ImportedFromDatabase",
                table: "AssetDependencies");
        }
    }
}
