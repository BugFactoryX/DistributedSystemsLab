#!/usr/bin/env bash
set -euo pipefail

hash_secret() {
    local credential hashed
    credential=$(cat "/run/secrets/$1")
    if [[ ! "$credential" =~ ^[0-9a-f]{64}$ ]]; then
        printf 'Invalid broker credential file for %s.\n' "$1" >&2
        return 1
    fi
    if ! hashed=$(rabbitmqctl -q hash_password "$credential" 2>/dev/null) ||
        [[ ! "$hashed" =~ ^[a-zA-Z0-9+/=]{48}$ ]]; then
        printf 'Could not hash the credential for %s.\n' "$1" >&2
        return 1
    fi
    printf '%s' "$hashed"
}

orders_hash=$(hash_secret orders_broker)
inventory_hash=$(hash_secret inventory_broker)
payments_hash=$(hash_secret payments_broker)

cat > /run/lab-broker/definitions.json <<EOF
{
  "vhosts": [{ "name": "lab" }],
  "users": [
    { "name": "orders", "password_hash": "$orders_hash", "hashing_algorithm": "rabbit_password_hashing_sha256", "tags": [] },
    { "name": "inventory", "password_hash": "$inventory_hash", "hashing_algorithm": "rabbit_password_hashing_sha256", "tags": [] },
    { "name": "payments", "password_hash": "$payments_hash", "hashing_algorithm": "rabbit_password_hashing_sha256", "tags": [] }
  ],
  "permissions": [
    { "user": "orders", "vhost": "lab", "configure": "^$", "write": "^lab[.]orders[.]out$", "read": "^lab[.]orders[.]in$" },
    { "user": "inventory", "vhost": "lab", "configure": "^$", "write": "^lab[.]inventory[.]out$", "read": "^lab[.]inventory[.]in$" },
    { "user": "payments", "vhost": "lab", "configure": "^$", "write": "^lab[.]payments[.]out$", "read": "^lab[.]payments[.]in$" }
  ],
  "exchanges": [
    { "name": "lab.orders.out", "vhost": "lab", "type": "direct", "durable": true, "auto_delete": false, "arguments": {} },
    { "name": "lab.inventory.out", "vhost": "lab", "type": "direct", "durable": true, "auto_delete": false, "arguments": {} },
    { "name": "lab.payments.out", "vhost": "lab", "type": "direct", "durable": true, "auto_delete": false, "arguments": {} },
    { "name": "lab.dead", "vhost": "lab", "type": "direct", "durable": true, "auto_delete": false, "arguments": {} }
  ],
  "queues": [
    { "name": "lab.orders.in", "vhost": "lab", "durable": true, "auto_delete": false, "arguments": { "x-queue-type": "quorum" } },
    { "name": "lab.inventory.in", "vhost": "lab", "durable": true, "auto_delete": false, "arguments": { "x-queue-type": "quorum" } },
    { "name": "lab.payments.in", "vhost": "lab", "durable": true, "auto_delete": false, "arguments": { "x-queue-type": "quorum" } },
    { "name": "lab.orders.dead", "vhost": "lab", "durable": true, "auto_delete": false, "arguments": { "x-queue-type": "quorum", "x-max-length-bytes": 8388608, "x-overflow": "reject-publish" } },
    { "name": "lab.inventory.dead", "vhost": "lab", "durable": true, "auto_delete": false, "arguments": { "x-queue-type": "quorum", "x-max-length-bytes": 8388608, "x-overflow": "reject-publish" } },
    { "name": "lab.payments.dead", "vhost": "lab", "durable": true, "auto_delete": false, "arguments": { "x-queue-type": "quorum", "x-max-length-bytes": 8388608, "x-overflow": "reject-publish" } }
  ],
  "bindings": [
    { "vhost": "lab", "source": "lab.orders.out", "destination": "lab.inventory.in", "destination_type": "queue", "routing_key": "lab.inventory.reserve-stock.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.orders.out", "destination": "lab.payments.in", "destination_type": "queue", "routing_key": "lab.payments.authorize-payment.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.inventory.out", "destination": "lab.orders.in", "destination_type": "queue", "routing_key": "lab.inventory.stock-reserved.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.inventory.out", "destination": "lab.orders.in", "destination_type": "queue", "routing_key": "lab.inventory.stock-rejected.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.payments.out", "destination": "lab.orders.in", "destination_type": "queue", "routing_key": "lab.payments.payment-authorized.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.payments.out", "destination": "lab.orders.in", "destination_type": "queue", "routing_key": "lab.payments.payment-declined.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.orders.out", "destination": "lab.inventory.in", "destination_type": "queue", "routing_key": "lab.inventory.commit-stock.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.orders.out", "destination": "lab.inventory.in", "destination_type": "queue", "routing_key": "lab.inventory.close-stock.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.orders.out", "destination": "lab.payments.in", "destination_type": "queue", "routing_key": "lab.payments.close-payment.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.inventory.out", "destination": "lab.orders.in", "destination_type": "queue", "routing_key": "lab.inventory.stock-committed.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.inventory.out", "destination": "lab.orders.in", "destination_type": "queue", "routing_key": "lab.inventory.stock-commit-rejected.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.inventory.out", "destination": "lab.orders.in", "destination_type": "queue", "routing_key": "lab.inventory.stock-closed.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.payments.out", "destination": "lab.orders.in", "destination_type": "queue", "routing_key": "lab.payments.payment-closed.v1", "arguments": {} },
    { "vhost": "lab", "source": "lab.dead", "destination": "lab.orders.dead", "destination_type": "queue", "routing_key": "orders", "arguments": {} },
    { "vhost": "lab", "source": "lab.dead", "destination": "lab.inventory.dead", "destination_type": "queue", "routing_key": "inventory", "arguments": {} },
    { "vhost": "lab", "source": "lab.dead", "destination": "lab.payments.dead", "destination_type": "queue", "routing_key": "payments", "arguments": {} }
  ],
  "policies": [
    { "vhost": "lab", "name": "orders-inbox", "pattern": "^lab[.]orders[.]in$", "apply-to": "quorum_queues", "priority": 10,
      "definition": { "dead-letter-exchange": "lab.dead", "dead-letter-routing-key": "orders", "dead-letter-strategy": "at-least-once", "overflow": "reject-publish", "max-length-bytes": 8388608, "delivery-limit": 8, "delayed-retry-type": "failed", "delayed-retry-min": 500, "delayed-retry-max": 8000 } },
    { "vhost": "lab", "name": "inventory-inbox", "pattern": "^lab[.]inventory[.]in$", "apply-to": "quorum_queues", "priority": 10,
      "definition": { "dead-letter-exchange": "lab.dead", "dead-letter-routing-key": "inventory", "dead-letter-strategy": "at-least-once", "overflow": "reject-publish", "max-length-bytes": 8388608, "delivery-limit": 8, "delayed-retry-type": "failed", "delayed-retry-min": 500, "delayed-retry-max": 8000 } },
    { "vhost": "lab", "name": "payments-inbox", "pattern": "^lab[.]payments[.]in$", "apply-to": "quorum_queues", "priority": 10,
      "definition": { "dead-letter-exchange": "lab.dead", "dead-letter-routing-key": "payments", "dead-letter-strategy": "at-least-once", "overflow": "reject-publish", "max-length-bytes": 8388608, "delivery-limit": 8, "delayed-retry-type": "failed", "delayed-retry-min": 500, "delayed-retry-max": 8000 } }
  ]
}
EOF

cat > /run/lab-broker/rabbitmq.conf <<'CONF'
definitions.import_backend = local_filesystem
definitions.local.path = /run/lab-broker/definitions.json
password_hashing_module = rabbit_password_hashing_sha256
CONF

exec docker-entrypoint.sh rabbitmq-server
