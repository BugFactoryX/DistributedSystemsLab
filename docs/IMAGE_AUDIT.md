# Container image audit

## ETAP 4 audit on 2026-12-15

Trivy 0.77.0 scanned the pinned images with the vulnerability database updated at 13:08 UTC and the Java database updated at 01:02 UTC on December 15. Both databases were within their update windows. The scanner counted individual package and CVE matches. Local JSON reports retain the exact images, affected versions, fixed versions and sources for every match.

| Image | High | Critical | Finding and disposition |
| --- | ---: | ---: | --- |
| PostgreSQL `18.7` on Debian 13 | 102 | 2 | Debian confirms `libxml2` `2.12.7+dfsg+really2.9.14-2.1+deb13u3` is affected by CVE-2026-6653. The scanner also found Go `v1.24.6` in `usr/local/bin/gosu` for CVE-2025-68121. The latter affects TLS session resumption in Go. Compose uses `gosu` for the startup privilege transition, and the PostgreSQL data listener remains private. [Debian advisory](https://security-tracker.debian.org/tracker/CVE-2026-6653) · [Go vulnerability entry](https://pkg.go.dev/vuln/GO-2026-4337) |
| RabbitMQ `4.4.1` on Ubuntu 26.04 | 3 | 0 | Three packages matched CVE-2026-136270 at `2.43-2ubuntu2.7`. Ubuntu records the fix at `2.43-2ubuntu2.8`. [Ubuntu advisory](https://ubuntu.com/security/CVE-2026-136270) |
| RabbitMQ `4.4.1-alpine` | 0 | 0 | The official Alpine variant at the same RabbitMQ version removed the three glibc findings. The pinned Compose definition uses this image. |
| Keycloak `26.8.2`, optimized for PostgreSQL | 2 | 0 | Trivy identifies CVE-2026-91403 in OpenJDK `1:21.0.13.1.2-1.2.el9` and CVE-2026-102554 in `com.google.guava:guava` `33.6.0-jre`. Red Hat directs RPM-based OpenJDK users to a `ca-certificates` package update for the first issue. Guava `33.7.2-jre` contains the deserialization fix for the second issue. These findings remain open against the pinned Keycloak distribution. [OpenJDK advisory](https://access.redhat.com/security/cve/cve-2026-91403) · [Red Hat Guava advisory](https://access.redhat.com/security/cve/cve-2026-102554) · [Guava release](https://github.com/google/guava/releases/tag/v33.7.2) |
| Gateway, Orders, Inventory and Payments on ASP.NET `10.0.16` | 0 | 0 | Each built runtime image passed the high and critical package scan. Locked NuGet restore also passed with high and critical warnings treated as errors. |

The Alpine broker started with the retained ETAP 3 RabbitMQ volume. RabbitMQ reported version `4.4.1`, the core hosts reached readiness, and the broker authorization integration test passed. The PostgreSQL volume also retained its original identity.

Later Gateway and Orders rebuilds retained byte-identical Debian package status files and .NET dependency manifests. A repeated Orders scan hit Trivy's timeout. The package comparison ties the successful scan to the unchanged dependency inventory in the rebuilt image.

The service roles use private databases and broker networks. The application sends typed order data to PostgreSQL, and the lab exposes Gateway and Keycloak on loopback. The scan establishes package presence. A reachable application path into the affected PostgreSQL XML parser or Guava Java deserialization still requires separate evidence.

Keep the PostgreSQL volume on its Debian/libc deployment until a compatible patched image or a migration rehearsal with collation and rollback qualification is available. Debian 13 still lists the XML package as affected. A Guava jar from a separate upstream release would change the Keycloak distribution and needs a supported image with regression evidence. PostgreSQL's unresolved critical findings block publication. Run a fresh scan for any image or dependency change. [Canonical Compose definition](../infra/compose.yaml)

## ETAP 5 audit on 2026-12-15

The pinned infrastructure images and all OS layers beneath the four application publish layers matched the previous audit. Trivy analyzed the dependency manifests extracted from the deployed Gateway, Orders, Inventory and Payments images with the same current advisory database. It found zero high and zero critical .NET package matches across 19, 30, 28 and 14 inventory entries respectively, including the application and workspace projects. Locked NuGet restore also passed with high and critical findings treated as errors.

The full image-archive scans stalled and were stopped. The qualified evidence covers the unchanged, previously scanned OS layers and the freshly examined runtime package manifests. The PostgreSQL and Keycloak findings remain open for publication.

## ETAP 6 audit on 2026-12-16

The deployed PostgreSQL, RabbitMQ and optimized Keycloak images had the same complete ordered layer digests as their earlier scans. Each final Gateway, Orders, Inventory and Payments image had the same seven OS layer digests as the earlier full application scans. Trivy 0.77.0 scanned the packaged `.deps.json` files extracted from those four exact containers. At the final scan time of 07:00 UTC, the vulnerability database was within its update window through December 16 at 13:08 UTC.

| Runtime image | External .NET packages | High | Critical |
| --- | ---: | ---: | ---: |
| Gateway | 17 | 0 | 0 |
| Orders | 27 | 0 | 0 |
| Inventory | 25 | 0 | 0 |
| Payments | 12 | 0 | 0 |

Locked NuGet restore passed with high and critical advisories treated as errors. A local Trivy secret scan of tracked and newly added candidate files found zero secrets. The OS scan evidence carries forward by identical layer digest. The current scan covers the application dependency layers through their extracted manifests. The PostgreSQL critical matches and both Keycloak high matches remain open for publication.
