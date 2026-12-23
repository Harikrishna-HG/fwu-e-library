using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Document.Repository.Data.Migrations
{
    /// <inheritdoc />
    public partial class CollegeAdminCollege : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CollegeId",
                table: "AspNetUsers",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_CollegeId",
                table: "AspNetUsers",
                column: "CollegeId");

            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_Colleges_CollegeId",
                table: "AspNetUsers",
                column: "CollegeId",
                principalTable: "Colleges",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Existing CollegeAdmins keep access to the college they created, when there is
            // exactly one. The rest are assigned by a SuperAdmin in Role Management.
            // EXEC, because in a generated script this shares a batch with the ALTER TABLE above
            // and SQL Server would reject the not-yet-existing column when compiling it.
            migrationBuilder.Sql("""
                EXEC(N'
                UPDATE u
                SET u.CollegeId = owned.CollegeId
                FROM AspNetUsers u
                JOIN (
                    SELECT CreatedByUserId, CAST(MIN(CAST(Id AS char(36))) AS uniqueidentifier) AS CollegeId
                    FROM Colleges
                    WHERE CreatedByUserId IS NOT NULL
                    GROUP BY CreatedByUserId
                    HAVING COUNT(*) = 1
                ) owned ON owned.CreatedByUserId = u.Id
                WHERE EXISTS (
                    SELECT 1
                    FROM AspNetUserRoles ur
                    JOIN AspNetRoles r ON r.Id = ur.RoleId
                    WHERE ur.UserId = u.Id AND r.Name = ''CollegeAdmin''
                );');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AspNetUsers_Colleges_CollegeId",
                table: "AspNetUsers");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_CollegeId",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "CollegeId",
                table: "AspNetUsers");
        }
    }
}
