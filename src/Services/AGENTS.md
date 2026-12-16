# Service implementation instructions

This scope covers the Orders, Inventory, and Payments host trees. Start from the [service boundaries](../../docs/ARCHITECTURE.md#service-boundaries) and [Distributed Systems Engineering rules](../../docs/engineering-guidelines.md#distributed-systems-engineering). Identify the owning service and load the applicable boundary, transaction, and verification rules.

For contract, test, or infrastructure changes, also open [contracts](../../contracts/AGENTS.md), [tests](../../tests/AGENTS.md), or [infrastructure](../../infra/AGENTS.md) instructions for the paths affected. Check the owning project's imports, deployment unit, migration path, and normal service entry points for the applicable change. [C# rules](../../docs/engineering-guidelines.md#c-coding-standards) · [Verification](../../docs/engineering-guidelines.md#verification-and-review)
