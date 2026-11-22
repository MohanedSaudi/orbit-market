# Claude backlog (for comparison with Gemini's)

Files:
- claude-backlog.csv: Initiative, Epic, Feature, Story and Task rows with parent keys, estimates, sprint, blocked-by, acceptance criteria, expected files and model tier. Import into GitHub Projects or Jira (map columns).
- sprint-plan-from-backlog.md: sprints computed from the backlog.
- stories/: user stories by module with their tasks.
- task-cards/: one card per task of Sprint 0 and Sprint 1.
- definition-of-done.md.

## Numbers
- Tasks: 718 (CHEAP 209, STANDARD 383, STRONG 126). Stories linked to tasks: 31.
- Developer-attention hours: Release 1 652, Release 2 236.
- Sprints at 20 h per week: R1 21, R2 8 (finishes in sprint S30, R1 ends in S21).
- At 30 h per week: R1 14, R2 5. At 40 h per week: R1 11, R2 4.

## Important finding
The earlier table in docs/plans/claude-sprint-plan.md assumed 14 sprints for Release 1. Built from the tasks, Release 1 needs about 21 sprints at 20 hours per week. The earlier table was optimistic. Treat this backlog as the more honest estimate, and calibrate it: after Sprint 0 and 1, compare planned hours with real hours and rescale.
Ways to shorten it: more weekly hours, fewer Release 1 modules (for example postpone Reporting exports), or fewer polish tasks.

## Assumptions
- Hours are developer attention, not agent time. They are estimates with no history behind them.
- Tiers: STRONG for domain logic of core modules, concurrency, money, security. CHEAP for endpoints, simple queries, EF configuration, Angular forms. STANDARD for the rest. Escalate after two failed attempts.
- Every task fits one agent session. Tasks are generated from the module use-case lists in docs/spec/modules/, so check the stories and refine acceptance criteria before you start a module.
