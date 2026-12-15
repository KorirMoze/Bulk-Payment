-- Least-privilege application role. Superusers bypass row-level security, so the API must never connect as one.
CREATE ROLE payrail_app LOGIN PASSWORD 'payrail_app_dev' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
GRANT CONNECT ON DATABASE payrail TO payrail_app;
GRANT USAGE ON SCHEMA public TO payrail_app;
-- Tables created by later migrations: read/insert/update only. ledger_entries is narrowed to SELECT/INSERT by its migration.
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT SELECT, INSERT, UPDATE ON TABLES TO payrail_app;
