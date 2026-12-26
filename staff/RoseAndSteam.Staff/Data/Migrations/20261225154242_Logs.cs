using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace RoseAndSteam.Staff.Data.Migrations
{
    /// <inheritdoc />
    public partial class Logs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "change_log",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    action = table.Column<string>(type: "text", nullable: false),
                    item_type = table.Column<string>(type: "text", nullable: false),
                    item_id = table.Column<string>(type: "text", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    db_user = table.Column<string>(type: "text", nullable: false, defaultValueSql: "session_user"),
                    account_id = table.Column<string>(type: "text", nullable: false),
                    account_name = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_change_log", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "security_log",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    @event = table.Column<string>(name: "event", type: "text", nullable: false),
                    result = table.Column<string>(type: "text", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    db_user = table.Column<string>(type: "text", nullable: false, defaultValueSql: "session_user"),
                    account_id = table.Column<string>(type: "text", nullable: true),
                    account_name = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_security_log", x => x.id);
                });

            // Checked here and not with CHECK constraints, because Postgres repeats
            // the whole refused row when one of those fails
            migrationBuilder.Sql("""
                CREATE FUNCTION public.check_log_entry() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp
                AS $$
                BEGIN
                    IF TG_TABLE_NAME = 'security_log' THEN
                        IF (NEW.event IN (
                            'account_created', 'account_removed', 'password_reset', 'two_factor_reset',
                            'password_checked', 'code_checked', 'recovery_code_checked', 'signed_out',
                            'address_wait_started', 'codes_paused', 'bot_check', 'logs_cleaned'
                        )) IS NOT TRUE THEN
                            RAISE check_violation USING MESSAGE = 'this event is not on the list';
                        ELSIF (NEW.result IN ('succeeded', 'failed', 'unavailable')) IS NOT TRUE THEN
                            RAISE check_violation USING MESSAGE = 'this result is not on the list';
                        END IF;
                    ELSE
                        IF (NEW.action IN ('added', 'changed', 'removed')) IS NOT TRUE THEN
                            RAISE check_violation USING MESSAGE = 'this action is not on the list';
                        ELSIF (NEW.item_type ~ '^[a-z_]{1,40}$') IS NOT TRUE THEN
                            RAISE check_violation USING MESSAGE = 'the item type must be a short code';
                        ELSIF (NEW.item_id ~ '^[A-Za-z0-9_-]{1,40}$') IS NOT TRUE THEN
                            RAISE check_violation USING MESSAGE = 'the item id must be a short code';
                        ELSIF NEW.account_id IS NULL THEN
                            RAISE check_violation USING MESSAGE = 'a change needs an account';
                        END IF;
                    END IF;

                    NEW.account_name := NULL;
                    IF NEW.account_id IS NOT NULL THEN
                        SELECT "UserName" INTO NEW.account_name
                        FROM public."AspNetUsers" WHERE "Id" = NEW.account_id;
                        IF NOT FOUND THEN
                            RAISE check_violation USING MESSAGE = 'this account does not exist';
                        END IF;
                    END IF;
                    RETURN NEW;
                END $$;
                REVOKE ALL ON FUNCTION public.check_log_entry() FROM PUBLIC;

                CREATE TRIGGER check_log_entry BEFORE INSERT ON security_log
                FOR EACH ROW EXECUTE FUNCTION public.check_log_entry();
                CREATE TRIGGER check_log_entry BEFORE INSERT ON change_log
                FOR EACH ROW EXECUTE FUNCTION public.check_log_entry();
                """);

            // SECURITY DEFINER lends the caller the table owner's rights for these
            // statements only. UTC, as 90 days counted across a clock change is an
            // hour out.
            migrationBuilder.Sql("""
                CREATE FUNCTION public.clean_logs(OUT security_removed bigint, OUT changes_removed bigint)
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
                REVOKE ALL ON FUNCTION public.clean_logs() FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION public.clean_logs() TO staff_cleanup;

                GRANT INSERT (event, result, account_id) ON security_log TO staff_app;
                GRANT INSERT (action, item_type, item_id, account_id) ON change_log TO staff_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION public.clean_logs()");

            migrationBuilder.DropTable(
                name: "change_log");

            migrationBuilder.DropTable(
                name: "security_log");

            migrationBuilder.Sql("DROP FUNCTION public.check_log_entry()");
        }
    }
}
