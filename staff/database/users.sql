-- The four database users. Each migration grants the others what they need on its
-- own tables, so a new table starts closed to all but staff_migrations.
\getenv migrations_password MIGRATIONS_PASSWORD
\getenv app_password APP_PASSWORD
\getenv cleanup_password CLEANUP_PASSWORD
\getenv accounts_password ACCOUNTS_PASSWORD

CREATE ROLE staff_migrations LOGIN PASSWORD :'migrations_password';
CREATE ROLE staff_app LOGIN PASSWORD :'app_password';
CREATE ROLE staff_cleanup LOGIN PASSWORD :'cleanup_password';
-- Only for the command line tool that adds and removes staff
CREATE ROLE staff_accounts LOGIN PASSWORD :'accounts_password';

-- Postgres lets every user connect and make temporary tables unless told not to
REVOKE ALL ON DATABASE rose_and_steam FROM PUBLIC;
GRANT CONNECT ON DATABASE rose_and_steam TO staff_migrations, staff_app, staff_cleanup, staff_accounts;

REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO staff_app, staff_cleanup, staff_accounts;
GRANT USAGE, CREATE ON SCHEMA public TO staff_migrations;
