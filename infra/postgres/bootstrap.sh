#!/usr/bin/env bash
set -euo pipefail

read_secret() {
    local value
    value=$(cat "/run/secrets/$1")
    if [[ ! "$value" =~ ^[0-9a-f]{64}$ ]]; then
        printf 'Invalid bootstrap credential file for %s.\n' "$1" >&2
        return 1
    fi
    printf '%s' "$value"
}

PGPASSWORD=$(read_secret postgres_admin)
export PGPASSWORD
# A failing credential statement must not echo credentials in PostgreSQL diagnostics.
export PGOPTIONS='-c log_statement=none -c log_min_error_statement=panic'

bootstrap_sql() {
    if ! psql --no-psqlrc --no-password --quiet --set=ON_ERROR_STOP=1 "$@" >/dev/null 2>&1; then
        printf 'PostgreSQL bootstrap failed while processing %s.\n' "$BOOTSTRAP_STEP" >&2
        return 1
    fi
}

create_role() {
    local role_name=$1
    local secret_name=${2:-$role_name}
    local credential
    credential=$(read_secret "$secret_name")
    BOOTSTRAP_STEP="role $role_name" ROLE_NAME="$role_name" ROLE_CREDENTIAL="$credential" bootstrap_sql <<'SQL'
\getenv role_name ROLE_NAME
\getenv credential ROLE_CREDENTIAL
SELECT format('CREATE ROLE %I LOGIN', :'role_name')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = :'role_name')
\gexec
SELECT format(
    'ALTER ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD %L',
    :'role_name', :'credential')
\gexec
SQL
}

create_database() {
    local database=$1
    local database_owner=$2
    BOOTSTRAP_STEP="database $database" bootstrap_sql --set="db=$database" --set="owner=$database_owner" <<'SQL'
SELECT format('CREATE DATABASE %I OWNER %I', :'db', :'owner')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = :'db')
\gexec
ALTER DATABASE :"db" OWNER TO :"owner";
REVOKE ALL ON DATABASE :"db" FROM PUBLIC;
SQL
}

configure_service() {
    local service=$1
    local migrator="${service}_migrator"
    local runtime="${service}_runtime"
    create_role "$migrator"
    create_role "$runtime"
    create_database "$service" "$migrator"
    BOOTSTRAP_STEP="grants for $service" bootstrap_sql --dbname="$service" \
        --set="db=$service" --set="owner=$migrator" --set="runtime=$runtime" <<'SQL'
GRANT CONNECT ON DATABASE :"db" TO :"runtime";
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO :"runtime";
CREATE SCHEMA IF NOT EXISTS migration AUTHORIZATION :"owner";
REVOKE ALL ON SCHEMA migration FROM PUBLIC;
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" IN SCHEMA public
REVOKE INSERT, UPDATE, DELETE ON TABLES FROM :"runtime";
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" IN SCHEMA public
GRANT SELECT ON TABLES TO :"runtime";
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" IN SCHEMA public
REVOKE ALL ON SEQUENCES FROM :"runtime";
SQL
}

BOOTSTRAP_STEP='maintenance database access' bootstrap_sql <<'SQL'
REVOKE CONNECT ON DATABASE postgres FROM PUBLIC;
REVOKE CONNECT ON DATABASE template1 FROM PUBLIC;
SQL

configure_service orders
configure_service inventory
configure_service payments

create_role lab_identity identity_database
create_database identity lab_identity
BOOTSTRAP_STEP='identity schema' bootstrap_sql --dbname=identity <<'SQL'
REVOKE ALL ON SCHEMA public FROM PUBLIC;
SQL
printf 'PostgreSQL ownership and roles are ready.\n'
