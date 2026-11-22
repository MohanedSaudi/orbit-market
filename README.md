# Orbit starter pack

Unzip into the root of your repository (it creates AGENTS.md, .agents/, docs/).

1. Open docs/prompts/01-gemini-planning-prompt.md and paste the prompt into Gemini (in Antigravity or the web app). Answer its questions, let it write docs/plans/gemini/.
2. Run docs/prompts/02-compare-plans-prompt.md to compare it with docs/plans/claude-sprint-plan.md and produce docs/plans/reconciled-plan.md.
3. Decide the open conflicts yourself, then freeze the plan.
4. Implement task by task: docs/prompts/03-implementer-prompt-and-task-card.md with a cheap model, strong model only where the card says so.
Keep AGENTS.md short and put the rules that matter into architecture tests.
