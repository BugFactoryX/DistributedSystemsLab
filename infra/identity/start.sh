#!/usr/bin/env bash
set -euo pipefail

read_secret() {
    local value
    value=$(cat "/run/secrets/$1")
    if [[ ! "$value" =~ ^[0-9a-f]{64}$ ]]; then
        printf 'Invalid identity credential file for %s.\n' "$1" >&2
        return 1
    fi
    printf '%s' "$value"
}

KC_DB_PASSWORD=$(read_secret identity_database)
LAB_IDENTITY_PROBE_SECRET=$(read_secret identity_probe)
export KC_DB_PASSWORD LAB_IDENTITY_PROBE_SECRET

if [[ "${1:-}" == bootstrap-provisioner || "${LAB_CORE_IDENTITY_BOOTSTRAP:-false}" == true ]]; then
    KC_BOOTSTRAP_ADMIN_CLIENT_ID=lab-bootstrap-provisioner
    KC_BOOTSTRAP_ADMIN_CLIENT_SECRET=$(read_secret oidc_bootstrap)
    export KC_BOOTSTRAP_ADMIN_CLIENT_ID KC_BOOTSTRAP_ADMIN_CLIENT_SECRET
fi

if [[ "${1:-}" == bootstrap-provisioner ]]; then
    exec /opt/keycloak/bin/kc.sh bootstrap-admin service --optimized --no-prompt \
        --client-id lab-bootstrap-provisioner --client-secret:env=KC_BOOTSTRAP_ADMIN_CLIENT_SECRET
fi

exec /opt/keycloak/bin/kc.sh start --optimized --import-realm
