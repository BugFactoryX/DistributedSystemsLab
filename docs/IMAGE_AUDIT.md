# Container image audit

## ETAP 4 audit on 2026-12-15

Trivy 0.77.0 scanned the pinned images with the vulnerability database updated at 13:08 UTC and the Java database updated at 01:02 UTC on December 15. Both databases were within their update windows. The scanner counted individual package and CVE matches. Local JSON reports retain the exact images, affected versions, fixed versions and sources for every match.

| Image | High | Critical | Finding and disposition |
| --- | ---: | ---: | --- |
| PostgreSQL `18.7` on Debian 13 | 102 | 2 | Debian confirms `libxml2` `2.12.7+dfsg+really2.9.14-2.1+deb13u3` is affected by CVE-2026-6653. The scanner also found Go `v1.24.6` in `usr/local/bin/gosu` for CVE-2025-68121. The latter affects TLS session resumption in Go. Compose uses `gosu` for the startup privilege transition, and the PostgreSQL data listener remains private. [Debian advisory](https://security-tracker.debian.org/tracker/CVE-2026-6653) · [Go vulnerability entry](https://pkg.go.dev/vuln/GO-2026-4337) |
| RabbitMQ `4.4.1` on Ubuntu 26.04 | 3 | 0 | Three packages matched CVE-2026-136270 at `2.43-2ubuntu2.7`. Ubuntu records the fix at `2.43-2ubuntu2.8`. [Ubuntu advisory](https://ubuntu.com/security/CVE-2026-136270) |
| RabbitMQ `4.4.1-alpine` | 0 | 0 | The official Alpine variant at the same RabbitMQ version removed the three glibc findings. The Compose definition at that time used this image. |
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

## Repository audit on 2026-12-24

Trivy 0.77.0 used the vulnerability database updated at 13:16 UTC and the Java database updated at 00:59 UTC on December 24. The counts below refer to package and CVE pairs before remediation.

| Image | High | Critical | Disposition |
| --- | ---: | ---: | --- |
| PostgreSQL 18.7 | 128 | 2 | The critical findings remain CVE-2026-6653 in Debian's libxml2 and CVE-2025-68121 in the Go standard library packaged with gosu. [Debian tracker](https://security-tracker.debian.org/tracker/CVE-2026-6653) · [Go advisory](https://pkg.go.dev/vuln/GO-2026-4337) |
| RabbitMQ 4.4.1-alpine | 3 | 0 | CVE-2026-124747 affects three BusyBox packages at 1.38.0-r9. Trivy lists 1.38.0-r12 as the fixed version. The current upstream tag still resolves to the pinned digest. |
| Keycloak 26.8.2, optimized | 13 | 0 | The OpenJDK and Guava findings remain open. The additional matches affect glibc, NSPR, NSS and SQLite. [OpenJDK advisory](https://access.redhat.com/security/cve/cve-2026-91403) · [Guava advisory](https://access.redhat.com/security/cve/cve-2026-102554) |
| Gateway, Orders, Inventory and Payments | 2 each | 0 each | Each image contains the Ubuntu `login` and `passwd` packages affected by CVE-2026-150246. [Ubuntu advisory](https://ubuntu.com/security/CVE-2026-150246) |

The newer PostgreSQL 18.7 index `sha256:5bf055c7e002b432aea71501b03b09c53097f68e4456a87529efb48637fae579` returned 114 high and two critical matches in a separate registry scan. [Official image metadata](https://hub.docker.com/v2/repositories/library/postgres/tags/18.7)

The Keycloak 26.8.4 upstream image at `sha256:d6fa62cdbf02f731d58ecc23d26dc90d3696a7bd839d6452189ad19b454bb165` returned one high match for CVE-2026-91403. A deployment change requires an optimized image scan, validation of the CA bundle and an identity regression run against retained realm data. [Keycloak releases](https://www.keycloak.org/downloads)

The four deployed application manifests contained 17 Gateway, 27 Orders, 25 Inventory and 12 Payments packages. The .NET dependency scan returned zero high or critical matches. Locked NuGet restore and the source secret scan also passed. The full image scans include the operating system packages. The findings remain open for publication.

## Remediation and qualification on 2026-12-24

Trivy 0.77.0 scanned all seven deployed images with the same databases and the HIGH and CRITICAL thresholds. The local Docker image IDs matched the running containers. The counts include every package and CVE pair at those severities. The [Compose definition](../infra/compose.yaml) pins the upstream image digests.

| Image | High before | High after | Critical before | Critical after |
| --- | ---: | ---: | ---: | ---: |
| PostgreSQL 18.7 on Debian 13 | 128 | 114 | 2 | 2 |
| RabbitMQ 4.4.1-alpine with Alpine 3.25 package updates | 3 | 0 | 0 | 0 |
| Keycloak 26.8.4, optimized | 13 | 1 | 0 | 0 |
| Gateway | 2 | 0 | 0 | 0 |
| Orders | 2 | 0 | 0 | 0 |
| Inventory | 2 | 0 | 0 | 0 |
| Payments | 2 | 0 | 0 | 0 |
| **Total** | **152** | **115** | **2** | **2** |

**PostgreSQL.** The updated 18.7 image removed 14 high matches. Debian 13 accounts for 85 high and one critical match. Trivy lists 82 affected package and CVE pairs and four deferred fixes, with no fixed Debian 13 version for these pairs. The critical CVE-2026-6653 remains in `libxml2` `2.12.7+dfsg+really2.9.14-2.1+deb13u3`. Debian lists the stable and security packages as affected. A distribution change requires collation, index, retained-data and rollback checks. [Debian tracker](https://security-tracker.debian.org/tracker/CVE-2026-6653)

The other 29 high matches and one critical match concern Go `v1.24.6` in `/usr/local/bin/gosu` 1.20. The Go fixes for CVE-2025-68121 include 1.24.13 and 1.25.7. The current PostgreSQL image still ships the earlier binary. A replacement needs a supported build and verification of startup privilege changes and data directory ownership. [Go advisory](https://pkg.go.dev/vuln/GO-2026-4337) · [gosu releases](https://github.com/tianon/gosu/releases)

**RabbitMQ.** The examined 4.4.2 Alpine image still contained BusyBox 1.38.0-r9. The 4.4.1 build upgrades `busybox`, `busybox-binsh` and `ssl_client` to 1.38.0-r13 from the Alpine 3.25 repository. The fixed version for CVE-2026-124747 is 1.38.0-r12. All three matches cleared. [Alpine package](https://pkgs.alpinelinux.org/package/v3.25/main/x86_64/busybox)

**Keycloak.** The optimized 26.8.4 image includes Guava 33.7.2-jre and removes the previous Guava, glibc, NSPR, NSS and SQLite matches. Trivy still reports CVE-2026-91403 in `java-21-openjdk-headless` `1:21.0.13.1.2-1.2.el9`. Red Hat directs RPM users to the CA update for CVE-2026-114406. The image contains the specified `ca-certificates` `2026.2.92_v9.0.319-90.3.el9_8` package. Inspection of all 118 entries in each of the Java and TLS PEM stores found neither affected root. The scanner match remains recorded. [OpenJDK advisory](https://access.redhat.com/security/cve/cve-2026-91403) · [CA update](https://access.redhat.com/errata/RHSA-2026:88459) · [Trust store bulletin](https://access.redhat.com/security/vulnerabilities/RHSB-2026-012)

**Application hosts.** The refreshed ASP.NET 10.0.16 base contains Ubuntu `login` and `passwd` `1:4.13+dfsg1-4ubuntu3.4`. The updated images cleared all eight CVE-2026-150246 matches. [Ubuntu advisory](https://ubuntu.com/security/CVE-2026-150246)

**Retained state.** An isolated lab confirmed a checkout on the previous images. After `Down` and `Up -CoreServices`, the same named volumes held one confirmed order, one allocated unit, one authorized payment and the existing realm. All six broker queues were present and empty. All seven hosts reached readiness. The [upgrade procedure](GETTING_STARTED.md#start-the-local-infrastructure) requires a backup for rollback.

**Publication remains blocked** by the open PostgreSQL findings and the remaining Keycloak scanner match. Recheck the full deployed images after any update.
