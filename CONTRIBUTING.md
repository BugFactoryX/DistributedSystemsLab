# Contributing

Start with the approved ETAP and the [root instructions](AGENTS.md). Follow the scoped instructions for every affected path. Identify the owner of the behavior, contract, configuration, or document. Keep public project material in English.

For a new capability, state the behavior or learning outcome, its owning component, and how someone can verify it. Use the [scenario template](docs/SCENARIO_TEMPLATE.md) for a runnable demonstration and update the [scenario index](docs/SCENARIO_INDEX.md). Route material architecture changes through the [ADR process](docs/adr/README.md).

## Verification

- For foundation and documentation changes, inspect the complete diff, including new files, exact path casing, links and anchors, rule references, and any changed configuration syntax. Examine publication candidates for credentials and private data.
- For a change to agent instructions, check the root-to-directory routes and the affected clients using the [compatibility guide](docs/AGENT_COMPATIBILITY.md).
- For runtime changes, use the commands in the [GitHub check map](.github/GITHUB_GUIDE.md#planned-checks) when the named inputs are present. Exercise the entry point and the real dependencies needed to establish the behavior claimed.
- Record checks as `PASS`, `FAIL`, `BLOCKED`, or `NOT APPLICABLE`, with the command or inspection and observed evidence. [Engineering verification](docs/engineering-guidelines.md#verification-and-review)

Inspect untracked additions explicitly on an unborn branch. For each new text file, `git diff --no-index -- /dev/null <path>` shows the addition without staging it. Exit code 1 indicates that the inputs differ. Use [the review template](.github/pull_request_template.md) for the full scope and results.

## Review and ETAP closure

Use the [risk-based workflow](docs/engineering-guidelines.md#risk-based-workflow) and [ETAP closure process](docs/engineering-guidelines.md#implementation-etap-closure). The reviewer traces findings to the affected path, behavior, and applicable rule. The developer reviews the acceptance evidence before authorizing closure or work on a later ETAP. Git and GitHub changes follow the [root approval rules](AGENTS.md#hard-rules).
