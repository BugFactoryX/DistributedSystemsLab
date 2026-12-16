# Coding agent compatibility

[AGENTS.md](../AGENTS.md) is the common entry point. Follow the [task routing](../AGENTS.md#task-routing) for every affected path. Open referenced rules explicitly unless the client documents support for the import syntax.

| Scope | Local instructions |
| --- | --- |
| `src/Services/` | [Business service owners](../src/Services/AGENTS.md) |
| `contracts/` | [Versioned wire contracts](../contracts/AGENTS.md) |
| `infra/` | [Compose, bootstrap and fault tests](../infra/AGENTS.md) |
| `tests/` | [Test and fixture ownership](../tests/AGENTS.md) |
| `docs/scenarios/` | [Demonstration guides](scenarios/AGENTS.md) |
| `src/DistributedSystemsLab.Console/` | [Planned console and CLI](../src/DistributedSystemsLab.Console/AGENTS.md) |

## Client discovery

| Client | Discovery and local evidence |
| --- | --- |
| OpenAI Codex | Starts its project chain at the repository root and walks to the working directory. Codex CLI 0.177.1 was observed loading the root instructions at checkout root and both the root and service scope when started in the Orders project. Open other affected descendant scopes when working across directories. [Codex project instructions](https://learn.chatgpt.com/docs/agent-configuration/agents-md) |
| Claude Code | The root [CLAUDE.md](../CLAUDE.md) imports `@AGENTS.md`. This is the compatibility path for a checkout with `CLAUDE.md` present. Read the relevant scoped files explicitly and inspect the active project memory in the selected client. The Claude session was unavailable during local qualification. [Claude Code memory](https://code.claude.com/docs/en/memory#agentsmd) |
| Cursor | Open the repository root and inspect active rules for the files in the task. The local Cursor CLI reported 3.32.24. Effective context and nested loading were unverified. [Grok Build Agents Window rules](https://docs.grok.com/build/agents-window/rules#agentsmd) |
| GitHub Copilot | The [repository-wide adapter](../.github/copilot-instructions.md) points to the common rules. Check the selected IDE, CLI or hosted review surface because instruction support varies. The adapter links were verified locally. Effective context and hosted Copilot review were unverified. [GitHub custom instructions](https://docs.github.com/en/copilot/how-tos/copilot-on-github/customize-copilot/add-custom-instructions/add-repository-instructions) |

## Verify instruction loading

1. Start a fresh read-only session at the repository root and at an affected directory. Record the client version, working directory, expected chain and observed files.
2. Use the client's effective-context inspector where available. In a Codex CLI build that exposes it, `codex debug prompt-input` renders the input locally. Report the repository instruction markers only and keep the assembled session input private.
3. For a cross-directory diff, open every affected scope, including a source and destination on moves. Record explicit reads separately from automatic discovery and from actual hosted review.

The [reference compatibility matrix](https://github.com/BugFactoryX/DesignPatterns/blob/453f3fe3e9592ef85992271b3ae3cade6e3dd200/docs/AGENT_COMPATIBILITY.md) records client checks in the DesignPatterns checkout. Use those checks as a procedure and gather separate evidence here.
