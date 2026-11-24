# Orbit Market — Developer Automation Scripts

Zero-dependency Node.js (`.mjs`) scripts that run on Windows, macOS, and Linux (no PowerShell execution-policy signing required) to keep AI coding costs low and enforce CI gates locally.

## Daily Task Loop

```powershell
# 1. See all unblocked tasks in reconciled Sprint 0 -> Release 1 order
node scripts/next-task.mjs --list

# 2. Print Pre-Flight Brief (goal, files, recommended model tier) & copy prompt + card to clipboard
node scripts/next-task.mjs

#    (Or pick a specific task by ID:)
node scripts/next-task.mjs --task ORB-008

# 3. Create the printed branch, open a FRESH chat at the printed Model Tier, and paste (Ctrl+V)
git checkout -b feat/orb-xxx-short-slug

# 4. Run zero-token local CI + <=300 LOC check before committing / opening PR
node scripts/verify-pr.mjs
#    Add --integration for Testcontainers or --web for Angular Nx checks

# 5. After you commit & merge the PR to main, mark the task done and preview what's next
node scripts/mark-done.mjs ORB-XXX
```

## Model Tier Quick Guide
- **CHEAP** (Flash / Mini / Haiku): DTOs, CRUD endpoints, EF configs, migrations, Angular forms/i18n, docs.
- **STANDARD** (Sonnet / Standard Pro): Application handlers, vertical slices, gateways, integration tests, Angular auth/state.
- **STRONG** (High-Reasoning Pro / Opus): Architecture spikes, Core DDD aggregates, concurrency SQL, ledger/money, security/BFF.
- **Escalation rule:** After **2 failed attempts**, open a fresh chat one tier higher with only the task card + exact error log.
