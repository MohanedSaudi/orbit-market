#!/usr/bin/env node
/**
 * Marks a completed Orbit Market task ID in docs/plans/done.txt, prints
 * reconciled sprint progress, and previews the next unblocked task.
 *
 * Usage:
 *   node scripts/mark-done.mjs ORB-001
 */
import fs from 'node:fs';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '..');

const rawId = process.argv[2];
if (!rawId) {
  console.error('Usage: node scripts/mark-done.mjs <ORB-XXX>');
  process.exit(1);
}
const id = rawId.trim().toUpperCase();

const backlogPath = path.join(repoRoot, 'docs', 'plans', 'gemini', 'backlog.csv');
const reconciledPath = path.join(repoRoot, 'docs', 'plans', 'reconciled-plan.md');
const donePath = path.join(repoRoot, 'docs', 'plans', 'done.txt');

const backlogText = fs.readFileSync(backlogPath, 'utf8');
if (!new RegExp(`^${id},`, 'm').test(backlogText)) {
  console.error(`Task ID '${id}' not found in docs/plans/gemini/backlog.csv.`);
  process.exit(1);
}

const doneList = fs.existsSync(donePath)
  ? fs.readFileSync(donePath, 'utf8').split(/\r?\n/).map((s) => s.trim()).filter(Boolean)
  : [];

if (doneList.map((s) => s.toUpperCase()).includes(id)) {
  console.log(`${id} is already recorded in docs/plans/done.txt.`);
} else {
  const needsNewline = fs.existsSync(donePath) && !fs.readFileSync(donePath, 'utf8').endsWith('\n');
  fs.appendFileSync(donePath, `${needsNewline ? '\n' : ''}${id}\n`, 'utf8');
  doneList.push(id);
  console.log(`Marked ${id} as DONE in docs/plans/done.txt.`);
}

const doneSet = new Set(doneList.map((s) => s.toUpperCase()));
if (fs.existsSync(reconciledPath)) {
  for (const line of fs.readFileSync(reconciledPath, 'utf8').split(/\r?\n/)) {
    const m = line.match(/^\|\s*\*\*(Sprint \d+)\*\*/);
    if (m && new RegExp(`\\b${id}\\b`).test(line)) {
      const ids = [...line.matchAll(/ORB-\d{3}/g)].map((x) => x[0]);
      const completed = ids.filter((x) => doneSet.has(x)).length;
      console.log(`${m[1]} progress: ${completed}/${ids.length} tasks completed.`);
      break;
    }
  }
}

console.log('\nPreviewing next unblocked task...');
execFileSync(process.execPath, [path.join(__dirname, 'next-task.mjs'), '--no-clipboard'], { stdio: 'inherit' });
