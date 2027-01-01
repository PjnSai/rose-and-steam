using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoseAndSteam.Staff.Data.Migrations
{
    /// <inheritdoc />
    public partial class Sessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "staff_sessions",
                columns: table => new
                {
                    token_hash = table.Column<string>(type: "text", nullable: false),
                    account_id = table.Column<string>(type: "text", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_staff_sessions", x => x.token_hash);
                    table.ForeignKey(
                        name: "FK_staff_sessions_AspNetUsers_account_id",
                        column: x => x.account_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_staff_sessions_account_id",
                table: "staff_sessions",
                column: "account_id");

            // The tool that resets and removes people needs only to end their sessions.
            // Removing an account needs no right here, as Postgres does it as the owner.
            migrationBuilder.Sql("""
                GRANT SELECT, INSERT, DELETE, UPDATE (last_used_at) ON staff_sessions TO staff_app;
                GRANT SELECT (account_id), DELETE ON staff_sessions TO staff_accounts;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "staff_sessions");
        }
    }
}
