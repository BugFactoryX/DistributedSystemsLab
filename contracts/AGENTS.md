# Contract instructions

This scope covers provider-owned REST and gRPC contracts, recipient-owned command schemas, and producer-owned event schemas. Apply [DIST-003 and DIST-004](../docs/engineering-guidelines.md#api-and-message-contracts) and the [versioning decision](../docs/adr/0008-contract-versioning.md). Identify the owners and actual consumers before changing a schema, wire value, fixture, or error contract.

For a contract change, inspect the affected provider, consumer, compatibility fixtures, and their local instructions. Record the version pairs and fixtures used as evidence. [Verification](../docs/engineering-guidelines.md#verification-and-review)
