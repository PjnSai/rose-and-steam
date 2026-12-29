using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoseAndSteam.Staff.Data.Migrations
{
    /// <inheritdoc />
    public partial class StaffAccountsUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Deleting an account needs no right on its other tables, as Postgres
            // removes those rows with the table owner's rights
            migrationBuilder.Sql("""
                GRANT SELECT, INSERT, UPDATE, DELETE ON "AspNetUsers" TO staff_accounts;
                GRANT SELECT, INSERT, UPDATE ON "AspNetUserTokens" TO staff_accounts;
                GRANT INSERT (event, result, account_id) ON security_log TO staff_accounts;

                REVOKE INSERT, DELETE ON "AspNetUsers", "AspNetUserTokens" FROM staff_app;
                REVOKE INSERT, UPDATE, DELETE ON "AspNetUserClaims" FROM staff_app;
                REVOKE ALL ON "AspNetUserLogins" FROM staff_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                REVOKE ALL ON "AspNetUsers", "AspNetUserTokens" FROM staff_accounts;
                REVOKE INSERT (event, result, account_id) ON security_log FROM staff_accounts;

                GRANT SELECT, INSERT, UPDATE, DELETE
                ON "AspNetUsers", "AspNetUserClaims", "AspNetUserLogins", "AspNetUserTokens"
                TO staff_app;
                """);
        }
    }
}
