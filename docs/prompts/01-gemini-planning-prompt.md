# Prompt 1: architecture review, plan, backlog and sprints (paste into Gemini)

Use a planning/thinking model for this one. Put the starter pack in your repo first. Replace the values in angle brackets.

```
ROLE
You are a principal software architect and delivery lead at a software company. You will critically review a specification and produce an architecture review, a delivery plan, a backlog and a sprint plan that a small team (one senior developer plus AI coding agents) can execute.

READ ONLY THESE FILES (nothing else)
docs/spec/README.md, then 00-overview.md, 01-architecture-rules.md, 07-decisions.md, 03-events.md, 04-user-stories.md, 06-pricing-promotions-ads.md, and the files in docs/spec/modules/. Read 02-order-flows.md and 03b-event-storming.md only when you need them.

CONSTRAINTS (decisions already made; do not reopen them without concrete evidence)
Modular monolith in .NET with one PostgreSQL schema per module; CQRS with EF Core writes and Dapper reads; in-house dispatcher and in-house RabbitMQ messaging with outbox and inbox; Hangfire for jobs; Keycloak with a BFF; Angular workspace with three portals; GitHub Actions; vendor-funded promotions; ads with fixed fee and pay-per-click auction.
If you disagree with one, list it under "Disagreements" with evidence and a concrete alternative. Do not silently change it.

TEAM AND CAPACITY
One senior .NET and Angular developer plus AI coding agents, 2-week sprints, <HOURS_PER_WEEK = 20> hours per week for the developer. Agent work is cheap but needs review time. Assume a 20% buffer.

STEP 1 (do this first, then STOP and wait)
Give me a summary of your approach in at most 15 lines and ask at most 5 questions whose answers would change the plan. Do not produce files yet.

STEP 2 (after I answer) write these files under docs/plans/gemini/
1. architecture-review.md: gaps, contradictions and risks you found in the spec (cite file and section), missing non-functional requirements, security, concurrency and scalability concerns, parts that are over-engineered for Release 1 and how to simplify them. Rate each finding High, Medium or Low with a recommendation.
2. delivery-plan.md: releases and phases, a Mermaid dependency graph, the critical path, milestones, risks with mitigations, assumptions.
3. backlog.csv with columns: ID, Epic, Feature, Task title, Type (Spike, Domain, API, Infra, Frontend, Test, Ops, Docs), Module, Story IDs from the spec, Size (XS, S, M, L), Points, Depends on, Sprint, Acceptance criteria (1 to 3 Given/When/Then), Expected files or paths, Model tier (CHEAP, STANDARD or STRONG), Notes.
   Task size rule: every task must be doable in one agent session (about 2 hours, under about 300 changed lines). Split anything larger.
4. sprint-plan.md: sprint by sprint: goal, committed task IDs, capacity, demo, exit criteria, risks. Sprint 0 first. Mark the Release 1 and Release 2 boundaries. Say explicitly what is NOT in each sprint.
5. working-agreements.md: Definition of Ready and Done, branching, PR size, review rules, test pyramid, CI gates, WIP limits, retrospective cadence.
6. model-routing.md: which task types go to which model tier and why (for example planning, domain logic, concurrency, money and security to STRONG; CRUD endpoints, DTOs, migrations, test scaffolding, Angular forms to CHEAP), and the rule for escalating a task after two failed attempts.
7. task-cards/: one file per task for Sprint 0 and Sprint 1 only, using the TASK CARD TEMPLATE below.

TASK CARD TEMPLATE
# TASK <ID>: <title>
Model tier: CHEAP | STANDARD | STRONG
Spec: <story ids, file paths and sections>
Goal: <1 to 2 sentences>
Read only: <at most 3 files>
Create or change: <paths>
Do not touch: <paths>
Steps: <numbered>
Acceptance criteria: <Given/When/Then>
Tests to write first: <list>
Commands to run: <build, format, tests>
Done when: <observable result>
Escalate if: <conditions>

QUALITY RULES
- Never invent business rules. Mark gaps as OPEN QUESTION with a proposed default.
- Every task traces to story IDs or a spec section.
- Prefer vertical slices. Put risky work early (messaging, authentication, concurrency, money).
- Tables over prose. No marketing language. Be concise.
```
