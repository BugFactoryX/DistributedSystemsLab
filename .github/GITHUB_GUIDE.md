# GitHub repository guide

The [CI workflow](workflows/ci.yml) runs on pull requests and pushes to `main`. Its matrix builds on Linux and Windows. The Linux job also starts a disposable Compose project and runs the full service suite.

## Checks in the workflow

| Check | Evidence |
| --- | --- |
| Locked restore and NuGet audit | `dotnet restore DistributedSystemsLab.slnx --locked-mode --source https://api.nuget.org/v3/index.json "-warnaserror:NU1900,NU1903,NU1904"` checks the tracked dependency graph and fails on audit source errors and high or critical findings. |
| Release build, formatting and whitespace | `dotnet build DistributedSystemsLab.slnx -c Release --no-restore` and `dotnet format DistributedSystemsLab.slnx --verify-no-changes --no-restore --severity info` verify the build and current source. Git checks the committed patch. Review additional working-tree files locally before submission. |
| Markdown links and anchors | Linux runs the digest-pinned Lychee image against tracked Markdown, including local anchors and images. The checkout is mounted read-only and the container runs offline. |
| Unit, architecture and contract checks | Both runners cover domain behavior, project dependencies, gRPC descriptors and messaging contracts. The live Linux suite also exercises published HTTP contracts. [Test projects](../tests/README.md) |
| Compose, PostgreSQL and migrations | Linux starts the [core-services profile](../docs/GETTING_STARTED.md#start-the-core-services) on a disposable project. Tests verify readiness, fixture isolation, actual migrations, schema constraints and runtime database grants. [Database verification](../docs/adr/0003-database-per-service.md#etap-3-service-migrations) |
| End-to-end and security | Linux exercises accepted and compensated orders, transactional messaging, recovery and trusted identity paths through the real hosts. [Scenario index](../docs/SCENARIO_INDEX.md) · [Identity verification](../docs/adr/0006-identity-and-security.md#etap-4-bearer-transport-and-authorization) |
| Teardown | The Linux job runs the ownership-checked reset even after a prior step fails. A failed reset is a failed job. |

Run the same locked restore, Release build and suites locally with the [getting started guide](../docs/GETTING_STARTED.md#run-the-infrastructure-tests). Record a missing required dependency as a failed prerequisite for an attempted job. [NuGet lockfiles](https://learn.microsoft.com/en-us/nuget/consume-packages/package-references-in-project-files#locking-dependencies) · [Lychee](https://github.com/lycheeverse/lychee)

## Planned checks

The expanded recovery, load, release and CLI qualification matrix is part of later ETAPs. Evaluate it when there are executable inputs and agreed criteria. [Implementation roadmap](../docs/ROADMAP.md#implementation-etaps)

## Publication evidence

- Scan the complete candidate for secrets. Include untracked files and check generated artifacts and diagnostics for credential exposure where applicable. [Secret-isolation acceptance](../docs/adr/0006-identity-and-security.md#etap-2-secret-isolation)
- Audit the effective container images and retain the image digests, scanner database date and disposition of open high and critical findings. [Image audit](../docs/IMAGE_AUDIT.md)
- Follow the [independent review and closure rules](../docs/engineering-guidelines.md#implementation-etap-closure). Record local checks and hosted runs as separate evidence.

## Workflow and branch governance

The workflow uses `contents: read`, pins external actions to reviewed commit SHAs and disables persisted checkout credentials. Keep release tokens and publishing jobs out of fork pull requests. [GitHub Actions secure use](https://docs.github.com/en/actions/reference/security/secure-use)

After authorization, configure a GitHub branch ruleset or equivalent branch protection that requires a pull request, successful results from the actual check names and approval independent of the author. Re-evaluate approvals after material updates. Confirm enforcement on the target branch with GitHub evidence, including blocked checks and missing approvals. [GitHub rulesets](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/about-rulesets)

[Contributing and review](../CONTRIBUTING.md) · [Repository approvals](../AGENTS.md#hard-rules)
