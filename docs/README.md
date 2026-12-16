# Project documentation

Start with the [local lab and verification commands](GETTING_STARTED.md). Use the [roadmap](ROADMAP.md) to check which capabilities have implementation or validation evidence.

| Guide | Purpose |
| --- | --- |
| [Architecture](ARCHITECTURE.md) | Deployment, service boundaries, messaging, transactions and data ownership. |
| [Architecture decisions](adr/README.md) | Accepted decisions, trade-offs and verification status. |
| [Learning guide](LEARNING_GUIDE.md) and [scenario index](SCENARIO_INDEX.md) | A path through runnable exercises and their expected outcomes. |
| [Scenario template](SCENARIO_TEMPLATE.md) | Requirements for a guide that accompanies a runnable scenario. |
| [Engineering guidelines](engineering-guidelines.md) | Canonical rules for planning, implementation and review. |
| [Governance migration](GOVERNANCE_MIGRATION.md) | Rule provenance, adaptations and reference-specific material. |
| [Agent compatibility](AGENT_COMPATIBILITY.md) | Instruction loading and observed client evidence. |
| [GitHub guide](../.github/GITHUB_GUIDE.md) | CI checks, release evidence and repository approvals. |
| [Container image audit](IMAGE_AUDIT.md) | Scanner versions, affected packages and publication blockers. |

## Documentation assets

Keep shared visual assets in [`docs/assets/`](assets/). The [project banner](assets/distributed-systems-lab-banner.png) is an original PNG. Architecture and sequence diagrams live as Mermaid source in the documents that explain them. Provide descriptive alt text when embedding a meaningful image.

[Repository home](../README.md) · [Contributing](../CONTRIBUTING.md)
