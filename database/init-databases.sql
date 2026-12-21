-- Chubb APAC Claims MVP · PostgreSQL bootstrap script
-- Run as a PostgreSQL superuser with psql, for example:
--   psql -h localhost -p 5432 -U postgres -f database/init-databases.sql
-- The application defaults to port 5433 (workspace-local cluster). Update the
-- connection strings in both appsettings.json files if you use port 5432.

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'chubb') THEN
        CREATE ROLE chubb LOGIN PASSWORD 'chubb_dev' CREATEDB;
    END IF;
END
$$;

SELECT 'CREATE DATABASE chubb_claims OWNER chubb'
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'chubb_claims')\gexec

SELECT 'CREATE DATABASE chubb_exposure OWNER chubb'
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'chubb_exposure')\gexec
