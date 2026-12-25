using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChangeGuard.ChangeRequestService.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddColumnChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ColumnChanges",
                table: "ChangeRequestAssets",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ColumnChanges",
                table: "ChangeRequestAssets");
        }
    }
}
