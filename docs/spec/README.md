# Orbit Market specification pack

Always read 00-overview.md and 01-architecture-rules.md first, then the module file, then only the other files the task needs.
Initial decisions are in 07-decisions.md. New decisions are recorded as docs/adr/NNNN-title.md.

| File | What it holds |
|---|---|
| 00-overview.md | Business, actors, releases, NFRs, glossary |
| 01-architecture-rules.md | Rules, pipeline, persistence, security, testing, stack |
| 02-order-flows.md | Order lifecycle and every variant |
| 02a-actor-lifecycles.md | Guest, buyer, vendor sequences |
| 03-events.md | Every integration event and its reactions |
| 03b-event-storming.md | Aggregates, invariants, policies, read models, hotspots |
| 04-user-stories.md | Stories with Given, when, then |
| 05-solution-tree.md | Folder and file layout (except module internals) |
| 06-pricing-promotions-ads.md | Promotions, commission, tiers, ads |
| 07-decisions.md | Why modules and concepts are modelled this way, ADRs |
| 08-frontend-rules.md | Angular workspace rules and commands |
| modules/*.md | One file per module: use cases, invariants, events, stories, expected files |
