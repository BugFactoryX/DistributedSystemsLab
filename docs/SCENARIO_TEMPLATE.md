# Scenario guide template

Name the guide using the stable scenario ID registered in the [index](SCENARIO_INDEX.md). State its difficulty, prerequisites, local profile, and implementation and verification status.

| Heading | What to include |
| --- | --- |
| Problem Statement | Describe the actual distributed behavior or failure the learner will observe. |
| Technical Background | Name the relevant protocols, boundaries, and guarantee assumptions. |
| Architecture Overview | Identify the participating hosts, dependencies, and deployment profile. |
| Service Responsibilities | Identify owners of data, contracts, and state transitions. |
| Communication and Event Flow | Include a Mermaid sequence diagram and event flow showing the actual participants and messages. |
| Failure Scenarios | Describe the activation point, scope, trigger, and expected application response. |
| Expected Behavior | State normal and failure outcomes and include representative observed output once available. |
| Recovery Strategy | Describe retry, compensation, reconciliation, and cleanup, as applicable. |
| Consistency Guarantees | Describe the scope and limits of durability, coordination, and duplicate handling. |
| Implementation Walkthrough | Link the real entry points, services, contracts, and tests. |
| Execution Instructions | Give the exact runnable command, profile, synthetic input, prerequisites, and teardown once implemented. |
| Verification Steps | State the assertions, relevant evidence or output, time bound, and recovery criteria. |
| Advantages and Disadvantages | Explain benefits and costs visible in this scenario. |
| Common Mistakes | Connect each mistake to a reproducible symptom and cause. |
| When to Use | Give a condition that justifies this design. |
| When Not to Use | Describe the conditions under which a simpler design suffices. |

Check the diagram, links, examples and packaged guide against the implementation. For a planned scenario, describe its intended behavior and evidence as plans. [Engineering verification](engineering-guidelines.md#verification-and-review) · [Scenario instructions](scenarios/AGENTS.md)
