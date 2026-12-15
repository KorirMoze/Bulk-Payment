-- Least-privilege application role. Superusers bypass row-level security, so the API must never connect as one.
CREATE ROLE payrail_app LOGIN PASSWORD 'payrail_app_dev' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
GRANT CONNECT ON DATABASE payrail TO payrail_app;
GRANT USAGE ON SCHEMA public TO payrail_app;
-- Tables created by EF Core migrations (run as postgres): read/insert/update only, never DELETE/TRUNCATE.
-- ledger_entries is additionally append-only through its trigger, which applies to every role.
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT SELECT, INSERT, UPDATE ON TABLES TO payrail_app;
