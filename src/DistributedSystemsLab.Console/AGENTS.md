# Console and CLI instructions

For menu or CLI work, apply [ARCH-002](../../docs/engineering-guidelines.md#architecture-and-dependency-boundaries) and [TEST-003](../../docs/engineering-guidelines.md#verification-and-review). Start at the scenario registry and the public entry point. Check the affected execution route, including redirectable CLI output or menu navigation as applicable.

For guide changes, trace the explicit scenario guide path from the registry through build and publish output. Coordinate changes to the guide itself with the [scenario instructions](../../docs/scenarios/AGENTS.md). [Resource integrity](../../docs/engineering-guidelines.md#structural-changes-and-reference-integrity)
