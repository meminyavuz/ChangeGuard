using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChangeGuard.ApprovalService.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRiskScore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Score",
                table: "Approvals",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Score",
                table: "Approvals");
        }
    }
}
