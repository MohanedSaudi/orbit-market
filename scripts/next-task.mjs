#!/usr/bin/env node
/**
 * Picks the next unblocked Orbit Market task (following docs/plans/reconciled-plan.md),
 * prints a Pre-Flight Brief (goal, files, recommended model tier), and copies the
 * ready-to-paste Implementer Prompt + Task Card to the system clipboard.
 *
 * Usage:
 *   node scripts/next-task.mjs
 *   node scripts/next-task.mjs --list
 *   node scripts/next-task.mjs --task ORB-008
 *   node scripts/next-task.mjs --start-branch
 *   node scripts/next-task.mjs --no-clipboard
 */
import fs from 'node:fs';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '..');

const args = process.argv.slice(2);
const listMode = args.includes('--list');
const noClipboard = args.includes('--no-clipboard');
const startBranch = args.includes('--start-branch');
const taskArgIdx = args.indexOf('--task');
const requestedTaskId = taskArgIdx !== -1 ? (args[taskArgIdx + 1] || '').toUpperCase() : null;

const backlogPath = path.join(repoRoot, 'docs', 'plans', 'gemini', 'backlog.csv');
const reconciledPath = path.join(repoRoot, 'docs', 'plans', 'reconciled-plan.md');
const donePath = path.join(repoRoot, 'docs', 'plans', 'done.txt');
const promptPath = path.join(repoRoot, 'docs', 'prompts', '03-implementer-prompt-and-task-card.md');
const cardsDir = path.join(repoRoot, 'docs', 'plans', 'gemini', 'task-cards');

function parseCsv(text) {
  const rows = [];
  let row = [];
  let field = '';
  let inQuotes = false;
  for (let i = 0; i < text.length; i++) {
    const ch = text[i];
    if (inQuotes) {
      if (ch === '"' && text[i + 1] === '"') {
        field += '"';
        i++;
      } else if (ch === '"') {
        inQuotes = false;
      } else {
        field += ch;
      }
    } else if (ch === '"') {
      inQuotes = true;
    } else if (ch === ',') {
      row.push(field);
      field = '';
    } else if (ch === '\r') {
      // skip
    } else if (ch === '\n') {
      row.push(field);
      field = '';
      if (row.length > 1 || row[0] !== '') rows.push(row);
      row = [];
    } else {
      field += ch;
    }
  }
  if (field.length > 0 || row.length > 0) {
    row.push(field);
    rows.push(row);
  }
  const headers = rows.shift();
  return rows.map((r) => Object.fromEntries(headers.map((h, idx) => [h, r[idx] ?? ''])));
}

const backlog = parseCsv(fs.readFileSync(backlogPath, 'utf8'));
const byId = new Map(backlog.map((r) => [r.ID, r]));

const done = new Set();
if (fs.existsSync(donePath)) {
  for (const line of fs.readFileSync(donePath, 'utf8').split(/\r?\n/)) {
    const trimmed = line.trim();
    if (trimmed && !trimmed.startsWith('#')) done.add(trimmed.toUpperCase());
  }
}

// Reconciled Sprint 0..10 order first, then R2 from backlog.csv
const ordered = [];
const seen = new Set();
if (fs.existsSync(reconciledPath)) {
  for (const line of fs.readFileSync(reconciledPath, 'utf8').split(/\r?\n/)) {
    const sprintMatch = line.match(/^\|\s*\*\*(Sprint \d+)\*\*/);
    if (!sprintMatch) continue;
    const sprintLabel = sprintMatch[1];
    for (const m of line.matchAll(/ORB-\d{3}/g)) {
      const id = m[0];
      if (byId.has(id) && !seen.has(id)) {
        seen.add(id);
        ordered.push({ task: byId.get(id), sprint: sprintLabel });
      }
    }
  }
}
const hasReconciled = ordered.length > 0;
for (const task of backlog) {
  if (!seen.has(task.ID)) {
    seen.add(task.ID);
    ordered.push({ task, sprint: hasReconciled ? `${task.Sprint} (R2)` : task.Sprint });
  }
}

function getEffectiveDeps(task) {
  // Per reconciled-plan.md, ORB-008 runs in Sprint 0 on Domain/Application before ORB-005 lands in Sprint 1
  if (task.ID === 'ORB-008') return ['ORB-002', 'ORB-004'];
  if (!task['Depends on'] || !task['Depends on'].trim()) return [];
  return task['Depends on'].split(';').map((s) => s.trim().toUpperCase()).filter(Boolean);
}

function isUnblocked(task) {
  return getEffectiveDeps(task).every((d) => done.has(d));
}

function modelGuidance(tier) {
  switch (tier) {
    case 'CHEAP':
      return 'CHEAP    -> Use fastest/lowest-cost model (Flash / Mini / Haiku). Boilerplate, DTOs, CRUD, forms, docs.';
    case 'STANDARD':
      return 'STANDARD -> Use mid-tier model (Sonnet / Standard Pro). Handlers, vertical slices, integration tests, UI state.';
    case 'STRONG':
      return 'STRONG   -> Use top reasoning model (High-Reasoning Pro / Opus). Domain invariants, concurrency, money, security, spikes.';
    default:
      return tier;
  }
}

if (listMode) {
  console.log('\n=== Remaining Unblocked Tasks (Reconciled Order) ===');
  const unblocked = ordered.filter((o) => !done.has(o.task.ID) && isUnblocked(o.task));
  if (unblocked.length === 0) {
    console.log('No unblocked tasks found. Check docs/plans/done.txt or dependencies.');
    process.exit(0);
  }
  console.log('ID       | Sprint    | Tier     | Size    | Module         | Title');
  console.log('---------+-----------+----------+---------+----------------+------------------------------------------');
  for (const o of unblocked) {
    const t = o.task;
    console.log(
      `${t.ID.padEnd(8)} | ${o.sprint.padEnd(9)} | ${t['Model tier'].padEnd(8)} | ${(t.Size + '(' + t.Points + 'pt)').padEnd(7)} | ${t.Module.padEnd(14)} | ${t['Task title']}`
    );
  }
  process.exit(0);
}

let selected;
if (requestedTaskId) {
  selected = ordered.find((o) => o.task.ID === requestedTaskId);
  if (!selected) {
    console.error(`Task ID '${requestedTaskId}' not found in backlog.csv.`);
    process.exit(1);
  }
  if (done.has(selected.task.ID)) {
    console.warn(`WARNING: ${selected.task.ID} is already in docs/plans/done.txt.`);
  }
  const missingDeps = getEffectiveDeps(selected.task).filter((d) => !done.has(d));
  if (missingDeps.length > 0) {
    console.warn(`WARNING: Unmet dependencies for ${selected.task.ID}: ${missingDeps.join(', ')}`);
  }
} else {
  selected = ordered.find((o) => !done.has(o.task.ID) && isUnblocked(o.task));
  if (!selected) {
    console.log('All tasks complete or blocked! Run with --list to inspect.');
    process.exit(0);
  }
}

const t = selected.task;
const cardPath = path.join(cardsDir, `${t.ID}.md`);
const slug = t['Task title'].toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 36).replace(/-$/, '');
const prefixMap = { Test: 'test', Docs: 'docs', Ops: 'chore', Spike: 'docs' };
const branchName = `${prefixMap[t.Type] || 'feat'}/${t.ID.toLowerCase()}-${slug}`;
const safeBranchCmd = `git fetch origin main; git checkout -B main origin/main; git checkout -b ${branchName}`;

console.log('\n================ PRE-FLIGHT TASK BRIEF ================');
console.log(`Task:           ${t.ID} — ${t['Task title']}`);
console.log(`Sprint / Size:  ${selected.sprint} | ${t.Size} (${t.Points} pts) | Type: ${t.Type} | Module: ${t.Module}`);
console.log(`Model Tier:     ${modelGuidance(t['Model tier'])}`);
console.log(`Stories / Spec: ${t['Story IDs']}`);
console.log(`Files to touch: ${t['Expected files or paths']}`);
console.log(`What it does:   ${t['Acceptance criteria']}`);
if (t.Notes) console.log(`Notes:          ${t.Notes}`);
console.log(`Git branch:     ${safeBranchCmd}`);
console.log('=======================================================');

if (startBranch) {
  const dirty = execFileSync('git', ['status', '--porcelain'], { cwd: repoRoot, encoding: 'utf8' }).trim();
  if (dirty) {
    console.error('\nERROR: Working tree has uncommitted changes. Commit or stash before using --start-branch.');
    process.exit(1);
  }
  console.log(`\nSyncing main with origin/main and creating ${branchName}...`);
  execFileSync('git', ['fetch', 'origin', 'main'], { cwd: repoRoot, stdio: 'inherit' });
  execFileSync('git', ['checkout', '-B', 'main', 'origin/main'], { cwd: repoRoot, stdio: 'inherit' });
  execFileSync('git', ['checkout', '-b', branchName], { cwd: repoRoot, stdio: 'inherit' });
}

const rawPrompt = fs.readFileSync(promptPath, 'utf8');
const fenceMatch = rawPrompt.match(/```\s*\r?\n(You are the implementer[\s\S]*?)```/);
const promptBlock = fenceMatch ? fenceMatch[1].trim() : rawPrompt.trim();

let cardContent;
if (fs.existsSync(cardPath)) {
  cardContent = fs.readFileSync(cardPath, 'utf8').trim();
  console.log(`Task card:      docs/plans/gemini/task-cards/${t.ID}.md`);
} else {
  console.log('Task card:      No static card yet (Sprint 2+). Auto-generated brief from backlog.csv (run /plan first if >150 LOC).');
  const moduleSpecPath = path.join(repoRoot, 'docs', 'spec', 'modules', `${t.Module}.md`);
  const readOnlyFiles = ['docs/spec/01-architecture-rules.md'];
  if (fs.existsSync(moduleSpecPath)) {
    readOnlyFiles.push(`docs/spec/modules/${t.Module}.md`);
  } else if (t.Module === 'Web') {
    readOnlyFiles.push('docs/spec/08-frontend-rules.md');
  } else {
    readOnlyFiles.push('docs/spec/07-decisions.md');
  }
  readOnlyFiles.push('docs/plans/reconciled-plan.md');

  cardContent = [
    `# TASK ${t.ID}: ${t['Task title']}`,
    `Model tier: ${t['Model tier']}`,
    `Spec: ${t['Story IDs']}`,
    `Goal: Complete ${t.ID} (${t['Task title']}) for module ${t.Module} within 1 session (<=300 LOC).`,
    `Read only: ${readOnlyFiles.join(', ')}`,
    `Create or change: ${t['Expected files or paths']}`,
    `Do not touch: docs/spec/, unrelated modules, applied migrations`,
    `Acceptance criteria: ${t['Acceptance criteria']}`,
    `Commands to run: node scripts/verify-pr.mjs`,
    `Notes: ${t.Notes}`
  ].join('\n');
}

const payload = `${promptBlock}\n\n---\n\n${cardContent}\n`;

if (!noClipboard) {
  try {
    if (process.platform === 'win32') {
      execFileSync('clip.exe', [], { input: payload, encoding: 'utf8' });
    } else if (process.platform === 'darwin') {
      execFileSync('pbcopy', [], { input: payload, encoding: 'utf8' });
    } else {
      execFileSync('xclip', ['-selection', 'clipboard'], { input: payload, encoding: 'utf8' });
    }
    console.log('\nCopied Implementer Prompt + Task Card to clipboard!');
    console.log('Next steps (after merging the previous PR on GitHub):');
    if (startBranch) {
      console.log(`  1. Already on fresh branch ${branchName} (based on origin/main).`);
    } else {
      console.log(`  1. ${safeBranchCmd}`);
      console.log('     (or run: node scripts/next-task.mjs --start-branch)');
    }
    console.log(`  2. Open a FRESH chat using a [${t['Model tier']}] model.`);
    console.log('  3. Paste (Ctrl+V), confirm the 5-line Pre-Flight Brief, and let it execute.');
  } catch (err) {
    console.warn(`Could not copy to clipboard automatically (${err.message}). Re-run with --no-clipboard.`);
  }
}
