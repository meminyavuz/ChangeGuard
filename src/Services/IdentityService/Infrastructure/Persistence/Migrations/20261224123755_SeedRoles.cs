using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ChangeGuard.IdentityService.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SeedRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "AspNetRoles",
                columns: new[] { "Id", "ConcurrencyStamp", "Name", "NormalizedName" },
                values: new object[,]
                {
                    { new Guid("0b5c4f0e-6a3d-4c53-9d0a-2f7f3f1c8a01"), "0b5c4f0e-6a3d-4c53-9d0a-2f7f3f1c8a01", "Admin", "ADMIN" },
                    { new Guid("7d1e9b62-58c4-4f0b-8e36-c4a95d20be02"), "7d1e9b62-58c4-4f0b-8e36-c4a95d20be02", "User", "USER" }
                });

            // Users registered before roles existed get the default role.
            migrationBuilder.Sql(
                """
                INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
                SELECT "Id", '7d1e9b62-58c4-4f0b-8e36-c4a95d20be02' FROM "AspNetUsers";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: new Guid("0b5c4f0e-6a3d-4c53-9d0a-2f7f3f1c8a01"));

            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: new Guid("7d1e9b62-58c4-4f0b-8e36-c4a95d20be02"));
        }
    }
}
