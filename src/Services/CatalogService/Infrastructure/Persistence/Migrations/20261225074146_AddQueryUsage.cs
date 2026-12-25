using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChangeGuard.CatalogService.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddQueryUsage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DatabaseUsers",
                columns: table => new
                {
                    Database = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    Name = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    AssetId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DatabaseUsers", x => new { x.Database, x.Name });
                    table.ForeignKey(
                        name: "FK_DatabaseUsers_Assets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ObservedColumns",
                columns: table => new
                {
                    AssetId = table.Column<Guid>(type: "uuid", nullable: false),
                    DependsOnId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ObservedColumns", x => new { x.AssetId, x.DependsOnId, x.Name });
                    table.ForeignKey(
                        name: "FK_ObservedColumns_AssetDependencies_AssetId_DependsOnId",
                        columns: x => new { x.AssetId, x.DependsOnId },
                        principalTable: "AssetDependencies",
                        principalColumns: new[] { "AssetId", "DependsOnId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "QueryStatistics",
                columns: table => new
                {
                    Database = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    Since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TakenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QueryStatistics", x => x.Database);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DatabaseUsers_AssetId",
                table: "DatabaseUsers",
                column: "AssetId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DatabaseUsers");

            migrationBuilder.DropTable(
                name: "ObservedColumns");

            migrationBuilder.DropTable(
                name: "QueryStatistics");
        }
    }
}
