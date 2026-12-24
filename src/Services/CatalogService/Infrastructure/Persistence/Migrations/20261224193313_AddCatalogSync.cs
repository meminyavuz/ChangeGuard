using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChangeGuard.CatalogService.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCatalogSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ManagedByClientId",
                table: "Assets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DeclaredByClient",
                table: "AssetDependencies",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ManagedByClientId",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "DeclaredByClient",
                table: "AssetDependencies");
        }
    }
}
