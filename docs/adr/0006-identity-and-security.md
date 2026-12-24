# ADR 0006 — Identity and security

**Decision status** — Accepted design.

**Implementation status** — The local Keycloak realm supports Authorization Code with PKCE and scoped client credentials. The Gateway and Orders validate caller access, and Inventory validates the Orders service identity on its gRPC endpoint.

## Context

The local lab demonstrates identity and trust boundaries across an API gateway, independent services, and shared local infrastructure. The protected paths need to be suitable for synthetic automation and interactive learning.

## Decision

Use Keycloak as the local OIDC issuer. Use Authorization Code with PKCE for interactive sign-in and scoped client credentials for service and automation identities. Validate token signature, issuer, audience, and expiration at the relevant boundaries, and authorize the requested operation by scope and resource policy. The Gateway checks route access and each owner checks access to its resources. Scope database roles and RabbitMQ privileges. Start with local capability isolation, generated scoped secrets, and HTTPS at Gateway and identity entry points. Keep the externally visible issuer consistent with trusted internal discovery. [Service identity rules](../engineering-guidelines.md#service-security-and-observability) · [Keycloak hostname and backchannel](https://www.keycloak.org/server/hostname)

Require TLS from the first bearer-token service call. Protect each hop carrying a bearer token, including the Gateway-to-service hop after TLS termination and direct service-to-service calls. Validate the peer certificate chain and hostname before sending credentials. [Bearer token transport](https://www.rfc-editor.org/rfc/rfc6750.html#section-5.3) · [TLS-terminating reverse proxies](https://www.rfc-editor.org/rfc/rfc9700.html#section-4.13)

## Alternatives considered

- A remotely hosted identity service could offload issuer operations. It introduces external credentials and availability dependencies into local exercises.
- A project-specific credential or token system would add protocol implementation risk. Established OAuth/OIDC and TLS components provide the capability the lab needs.

## Consequences

The local environment needs issuer bootstrap, trust configuration, role setup, and safe secret delivery. Use synthetic identities and payment inputs. Secure paths and authorization tests start when the first ingress and service paths appear. ETAP 8 extends transport and boundary qualification to advanced key rotation and the selected mTLS exercise.

## Verification

### ETAP 2 secret isolation

- Use a synthetic canary secret and token in a disposable local environment. Verify that only the authorized consumer can read the secret and that other containers and fixture identities cannot reach its storage or runtime mount.
- Verify that the synthetic secret is absent from build contexts that have no need for it, image layers and metadata, build artifacts, and published diagnostics. Apply the check to the build outputs introduced by the milestone.
- Exercise redaction of the synthetic secret and token on diagnostic paths, including a failure. Record pass or fail evidence without printing the canary values.

### ETAP 4 bearer transport and authorization

The public token issuer is the loopback Keycloak URL. Service discovery and token acquisition use Keycloak's internal HTTPS address. The lab provisions separate TLS keys for Keycloak, Gateway, Orders, and Inventory and mounts the lab CA for peer validation. Orders and Gateway accept the `orders-api` audience with route-specific `orders.read` or `orders.write` scope. Inventory accepts the `inventory-api` audience and `inventory.availability` for the Orders automation identity. Orders derives the caller key from the verified issuer and subject before reading or writing an order.

- Exercise the first bearer-token routes through the Gateway and between service processes. Verify TLS trust and certificate chain and hostname validation on every hop that forwards a token. An untrusted or mismatched certificate must prevent credential forwarding.
- Exercise valid signature, issuer, audience, expiration, and supported scopes. Verify rejection with an invalid issuer or audience, an expired or invalidly signed token, a missing scope, and an authenticated caller lacking access to the target resource.

Verify database and broker least privilege and local port exposure at each relevant milestone. Qualify key rotation and the selected mTLS exercise in ETAP 8.

The Keycloak 26.8.4 upgrade used the retained realm database. The optimized image uses the Red Hat CA package for its Java trust store. Check the effective trust roots and the live OIDC flows after each image update. [Image audit](../IMAGE_AUDIT.md)
