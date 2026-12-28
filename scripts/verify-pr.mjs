#!/usr/bin/env node
/**
 * Zero-token local CI & PR-size gate before human review or commit.
 * Runs format check, build (-warnaserror), fast + architecture tests,
 * optional integration/web checks, changed-LOC check (<=300 LOC),
 * and guards against accidental docs/spec/ edits.
 *
 * Usage:
 *   node scripts/verify-pr.mjs
 *   node scripts/verify-pr.mjs --integration
 *   node scripts/verify-pr.mjs --web
 *   node scripts/verify-pr.mjs --base main
 */
import fs from 'node:fs';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '..');

const args = process.argv.slice(2);
const runIntegration = args.includes('--integration');
const forceWeb = args.includes('--web');
const baseIdx = args.indexOf('--base');
const baseBranch = baseIdx !== -1 ? (args[baseIdx + 1] || 'main') : 'main';

function run(cmd, cmdArgs) {
  if (process.platform === 'win32' && cmd === 'pnpm') {
    const comspec = process.env.ComSpec || 'cmd.exe';
    execFileSync(comspec, ['/d', '/s', '/c', 'pnpm.cmd', ...cmdArgs], {
      cwd: repoRoot,
      stdio: 'inherit',
    });
    return;
  }
  execFileSync(cmd, cmdArgs, { cwd: repoRoot, stdio: 'inherit' });
}

function capture(cmd, cmdArgs) {
  try {
    return execFileSync(cmd, cmdArgs, { cwd: repoRoot, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] });
  } catch {
    return '';
  }
}

console.log('\n[1/5] Checking code formatting (dotnet format --verify-no-changes)...');
run('dotnet', ['format', '--verify-no-changes']);

console.log('\n[2/5] Building solution (dotnet build -warnaserror)...');
run('dotnet', ['build', '-warnaserror']);

console.log('\n[3/5] Running fast & architecture tests...');
run('dotnet', ['test', '--no-build', '--filter', 'Category!=Integration']);

if (runIntegration) {
  console.log('\n[3b/5] Running Testcontainers integration tests...');
  run('dotnet', ['test', '--no-build', '--filter', 'Category=Integration']);
}

const originMainSha = capture('git', ['rev-parse', '--verify', 'origin/main']).trim();
const localMainSha = capture('git', ['rev-parse', '--verify', baseBranch]).trim();
const effectiveBase = baseIdx === -1 && originMainSha ? 'origin/main' : baseBranch;

const webDir = path.join(repoRoot, 'web', 'orbit-web');
const diffNames = capture('git', ['diff', '--name-only', effectiveBase]).split(/\r?\n/).filter(Boolean);
const untracked = capture('git', ['ls-files', '--others', '--exclude-standard']).split(/\r?\n/).filter(Boolean);
const changedFiles = [...new Set([...diffNames, ...untracked])];
const webChanged = changedFiles.some((f) => f.startsWith('web/orbit-web/'));

if (fs.existsSync(webDir) && (forceWeb || webChanged)) {
  console.log('\n[4/5] Running Angular Nx affected lint/test/build & format:check...');
  run('pnpm', ['--dir', webDir, 'nx', 'affected', '-t', 'lint', 'test', 'build', `--base=${effectiveBase}`]);
  run('pnpm', ['--dir', webDir, 'nx', 'format:check', `--base=${effectiveBase}`]);
} else {
  console.log('\n[4/5] Skipping web checks (no web/orbit-web changes).');
}

console.log(`\n[5/5] Checking PR size (<=300 LOC) & protected paths vs ${baseBranch}...`);
if (originMainSha && localMainSha && originMainSha !== localMainSha && baseBranch === 'main') {
  console.warn('WARNING: Local "main" is out of sync with "origin/main". Run: git fetch origin main; git branch -f main origin/main');
}
const branchCommits = capture('git', ['log', '--oneline', `${effectiveBase}..HEAD`]).split(/\r?\n/).filter(Boolean);
const distinctOrbIds = [...new Set(branchCommits.flatMap((line) => line.match(/ORB-\d{3}/g) || []))];
if (distinctOrbIds.length > 1) {
  console.warn(
    `WARNING: This branch contains commits from multiple tasks (${distinctOrbIds.join(', ')}) relative to ${effectiveBase}. ` +
    'If the earlier task was squash-merged on GitHub, this will cause merge conflicts. ' +
    'Always branch from fresh origin/main (node scripts/next-task.mjs --start-branch).'
  );
}
const ignoredLoc = /packages\.lock\.json$|pnpm-lock\.yaml$|Designer\.cs$|\.g\.cs$|^docs\/plans\//;
const numstat = capture('git', ['diff', '--numstat', effectiveBase]).split(/\r?\n/).filter(Boolean);
let loc = 0;
for (const line of numstat) {
  const [added, deleted, file] = line.split('\t');
  if (!file || !/^\d+$/.test(added) || !/^\d+$/.test(deleted) || ignoredLoc.test(file)) continue;
  loc += Number(added) + Number(deleted);
}
for (const file of untracked) {
  const fullPath = path.join(repoRoot, file);
  if (ignoredLoc.test(file) || !fs.existsSync(fullPath) || !fs.statSync(fullPath).isFile()) continue;
  const buf = fs.readFileSync(fullPath);
  if (!buf.includes(0) && buf.length > 0) loc += buf.toString('utf8').replace(/\r?\n$/, '').split(/\r?\n/).length;
}

const specChanges = changedFiles.filter((f) => f.startsWith('docs/spec/'));
if (specChanges.length > 0) {
  console.warn(`WARNING: Protected docs/spec/ files modified: ${specChanges.join(', ')}. Confirm explicit approval (e.g., ORB-021).`);
}

if (loc > 300) {
  console.warn(`WARNING: Changed hand-authored LOC vs ${baseBranch} is ${loc} (target <= 300 LOC). Consider splitting before PR.`);
} else {
  console.log(`Changed hand-authored LOC vs ${baseBranch}: ${loc} (within <= 300 LOC target).`);
}

console.log('\nALL LOCAL GATES PASSED.');
