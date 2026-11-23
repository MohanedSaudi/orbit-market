---
name: implement-plan
description: Implement an approved plan from docs/plans in small steps with tests first. Use only after the plan is approved.
---
# Implement an approved plan

1. Open the approved plan in docs/plans/ that the developer names.
2. Write tests first, then the code, in small steps.
3. Touch only the files in the plan. If you need more, stop and ask.
4. Run dotnet build -warnaserror, dotnet format and the tests (or the pnpm nx commands for web work). Fix failures.
5. Do not commit or push. End with a short summary: changed files, test results (including failures), open questions.
