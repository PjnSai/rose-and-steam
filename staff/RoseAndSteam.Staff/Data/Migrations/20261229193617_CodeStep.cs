using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoseAndSteam.Staff.Data.Migrations
{
    /// <inheritdoc />
    public partial class CodeStep : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "LastCodeStep",
                table: "AspNetUsers",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            // All the web app needs, to mark a code as used. Not the password hash.
            migrationBuilder.Sql("""
                REVOKE UPDATE ON "AspNetUsers", "AspNetUserTokens" FROM staff_app;
                GRANT UPDATE ("LastCodeStep") ON "AspNetUsers" TO staff_app;
                GRANT UPDATE ("Value") ON "AspNetUserTokens" TO staff_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // On a whole table, this takes away the rights on its columns too
            migrationBuilder.Sql("""
                REVOKE UPDATE ON "AspNetUsers", "AspNetUserTokens" FROM staff_app;
                GRANT UPDATE ON "AspNetUsers", "AspNetUserTokens" TO staff_app;
                """);

            migrationBuilder.DropColumn(
                name: "LastCodeStep",
                table: "AspNetUsers");
        }
    }
}
