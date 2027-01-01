using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoseAndSteam.Staff.Data.Migrations
{
    /// <inheritdoc />
    public partial class SignInTries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sign_in_tries",
                columns: table => new
                {
                    who = table.Column<string>(type: "text", nullable: false),
                    batch = table.Column<Guid>(type: "uuid", nullable: false),
                    tries = table.Column<int>(type: "integer", nullable: false),
                    last_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    wait_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sign_in_tries", x => x.who);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sign_in_tries_last_at",
                table: "sign_in_tries",
                column: "last_at");

            // The app can't change whose count it is. The tool that resets a password
            // clears that account's wrong codes, and needs nothing more.
            migrationBuilder.Sql("""
                GRANT SELECT, INSERT, DELETE, UPDATE (batch, tries, last_at, wait_until) ON sign_in_tries TO staff_app;
                GRANT SELECT (who), DELETE ON sign_in_tries TO staff_accounts;
                """);

            // As before, and also old counts. Replacing it keeps who may run it.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION public.clean_logs(OUT security_removed bigint, OUT changes_removed bigint)
                LANGUAGE plpgsql SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                SET timezone = 'UTC'
                AS $$
                BEGIN
                    DELETE FROM public.security_log WHERE at < now() - interval '90 days';
                    GET DIAGNOSTICS security_removed = ROW_COUNT;
                    DELETE FROM public.change_log WHERE at < now() - interval '1 year';
                    GET DIAGNOSTICS changes_removed = ROW_COUNT;
                    DELETE FROM public.sign_in_tries WHERE last_at <= now() - interval '48 hours';
                    INSERT INTO public.security_log (event, result) VALUES ('logs_cleaned', 'succeeded');
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // As the Logs migration made it
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION public.clean_logs(OUT security_removed bigint, OUT changes_removed bigint)
                LANGUAGE plpgsql SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                SET timezone = 'UTC'
                AS $$
                BEGIN
                    DELETE FROM public.security_log WHERE at < now() - interval '90 days';
                    GET DIAGNOSTICS security_removed = ROW_COUNT;
                    DELETE FROM public.change_log WHERE at < now() - interval '1 year';
                    GET DIAGNOSTICS changes_removed = ROW_COUNT;
                    INSERT INTO public.security_log (event, result) VALUES ('logs_cleaned', 'succeeded');
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "sign_in_tries");
        }
    }
}
