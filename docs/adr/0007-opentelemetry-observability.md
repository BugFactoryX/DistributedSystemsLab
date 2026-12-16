# ADR 0007 — OpenTelemetry observability

**Decision status** — Accepted design.

**Implementation status** — The three core hosts emit OpenTelemetry spans and metrics with structured process logs. The full observability profile is scheduled for ETAP 9.

## Context

A learner needs to connect a client request to asynchronous handlers, a saga state change, and recovery. Each added runtime path needs a trustworthy way to diagnose latency, duplication, and backlog.

## Decision

Use OpenTelemetry for traces and metrics, and structured process logs with trace and correlation context. Propagate W3C trace context over HTTP, gRPC and message headers. Connect long-running async operations and retries with the applicable trace context or span links. Make readiness, processing latency, backlog, retries, deduplication and recovery observable. Keep labels bounded and remove sensitive values from diagnostic signals. An optional Compose profile supplies an OTel Collector, Prometheus, Grafana and Tempo. [Observability rules](../engineering-guidelines.md#service-security-and-observability) · [W3C Trace Context](https://www.w3.org/TR/trace-context/)

## Alternatives considered

- A log-only setup has low startup cost. It makes cross-service dependency behavior and latency harder to observe.
- Always enabling the dashboard and trace store simplifies demonstration setup for tracing. A separate profile keeps core resource requirements lower.

## Consequences

Develop feature-level correlation and health with the first service paths. Start a metrics and trace UI only for scenarios that use it. Tempo and Prometheus retain their own signal data, and process logs remain usable on the base stack.

## Verification

From ETAP 3, assert appropriate identifiers, readiness and redaction at new entry points. In ETAP 9, trace a confirmed and a compensated order and attribute the injected failure and recovery to the responsible service boundary.
