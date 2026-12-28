#!/usr/bin/env node
/**
 * Automated PostgreSQL 18 PITR Restore Drill for Orbit Market (ORB-074).
 * Proves RPO <= 5 minutes and RTO <= 30 minutes, followed by ledger trial-balance
 * and service health smoke checks.
 *
 * Modes:
 *   --mode local-docker  Spins up ephemeral PostgreSQL 18 containers with WAL archiving
 *                        and pg_basebackup to prove end-to-end PITR locally.
 *   --mode azure         Executes `az postgres flexible-server restore` against a target
 *                        Azure PostgreSQL Flexible Server (staging/DR) and verifies SLA.
 */
import { execFileSync, spawnSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';

export const DEFAULT_RPO_MAX_MINUTES = 5;
export const DEFAULT_RTO_MAX_MINUTES = 30;
const POSTGRES_IMAGE = 'postgres:18-alpine';

export function parseArgs(argv) {
  const opts = {
    mode: 'local-docker',
    resourceGroup: process.env.ORBIT_PG_RESOURCE_GROUP ?? '',
    sourceServer: process.env.ORBIT_PG_SOURCE_SERVER ?? '',
    restoredServer: process.env.ORBIT_PG_RESTORED_SERVER ?? '',
    subnet: process.env.ORBIT_PG_SUBNET_ID ?? '', privateDnsZone: process.env.ORBIT_PG_PRIVATE_DNS_ZONE_ID ?? '',
    restoredDbName: process.env.ORBIT_PG_RESTORED_DB ?? 'orbit_market', restoredDbUser: process.env.ORBIT_PG_RESTORED_USER ?? 'postgres',
    apiUrl: process.env.ORBIT_API_URL ?? '',
    workerUrl: process.env.ORBIT_WORKER_URL ?? '',
    bffUrl: process.env.ORBIT_BFF_URL ?? '',
    authTokenEnv: 'ORBIT_FINANCE_TOKEN',
    currency: 'EGP',
    rpoMaxMinutes: DEFAULT_RPO_MAX_MINUTES,
    rtoMaxMinutes: DEFAULT_RTO_MAX_MINUTES,
    faultTimeUtc: '',
    restoreTimeUtc: '',
    confirmDestructiveDrill: false,
    dryRun: false,
    keepLocalContainers: false,
  };

  for (let i = 0; i < argv.length; i += 1) {
    const arg = argv[i];
    const next = () => {
      if (i + 1 >= argv.length) {
        throw new Error(`Missing value for ${arg}`);
      }
      i += 1;
      return argv[i];
    };

    switch (arg) {
      case '--mode':
        opts.mode = next();
        break;
      case '--resource-group':
        opts.resourceGroup = next();
        break;
      case '--source-server':
        opts.sourceServer = next();
        break;
      case '--restored-server':
        opts.restoredServer = next();
        break;
      case '--subnet': opts.subnet = next(); break;
      case '--private-dns-zone': opts.privateDnsZone = next(); break;
      case '--restored-db-name': opts.restoredDbName = next(); break;
      case '--restored-db-user': opts.restoredDbUser = next(); break;
      case '--api-url':
        opts.apiUrl = next().replace(/\/+$/, '');
        break;
      case '--worker-url':
        opts.workerUrl = next().replace(/\/+$/, '');
        break;
      case '--bff-url':
        opts.bffUrl = next().replace(/\/+$/, '');
        break;
      case '--auth-token-env':
        opts.authTokenEnv = next();
        break;
      case '--currency':
        opts.currency = next().toUpperCase();
        break;
      case '--rpo-max-minutes':
        opts.rpoMaxMinutes = Number(next());
        break;
      case '--rto-max-minutes':
        opts.rtoMaxMinutes = Number(next());
        break;
      case '--fault-time-utc':
        opts.faultTimeUtc = next();
        break;
      case '--restore-time-utc':
        opts.restoreTimeUtc = next();
        break;
      case '--confirm-destructive-drill':
        opts.confirmDestructiveDrill = true;
        break;
      case '--dry-run':
        opts.dryRun = true;
        break;
      case '--keep-local-containers':
        opts.keepLocalContainers = true;
        break;
      case '--help':
      case '-h':
        opts.help = true;
        break;
      default:
        throw new Error(`Unknown argument: ${arg}`);
    }
  }

  if (!['local-docker', 'azure'].includes(opts.mode)) {
    throw new Error(`Invalid --mode "${opts.mode}". Expected "local-docker" or "azure".`);
  }
  if (!Number.isFinite(opts.rpoMaxMinutes) || opts.rpoMaxMinutes <= 0) {
    throw new Error(`Invalid --rpo-max-minutes "${opts.rpoMaxMinutes}". Must be > 0.`);
  }
  if (!Number.isFinite(opts.rtoMaxMinutes) || opts.rtoMaxMinutes <= 0) {
    throw new Error(`Invalid --rto-max-minutes "${opts.rtoMaxMinutes}". Must be > 0.`);
  }

  return opts;
}

export function computeRestoreTargetUtc(markerUtc, faultUtc) {
  const markerMs = markerUtc.getTime();
  const faultMs = faultUtc.getTime();
  if (faultMs <= markerMs) {
    throw new Error('faultUtc must be strictly after markerUtc.');
  }
  // Pick midpoint between marker commit and simulated fault, capped <= 4 minutes before fault
  const fourMinutesMs = 4 * 60 * 1000;
  const candidateMs = Math.max(markerMs + Math.floor((faultMs - markerMs) / 2), faultMs - fourMinutesMs);
  return new Date(Math.min(candidateMs, faultMs - 1000));
}

export function evaluateRpoRto({
  restoreTargetUtc,
  faultUtc,
  restoreStartedUtc,
  restoreCompletedUtc,
  rpoMaxMinutes = DEFAULT_RPO_MAX_MINUTES,
  rtoMaxMinutes = DEFAULT_RTO_MAX_MINUTES,
}) {
  const rpoSeconds = Math.max(0, Math.round((faultUtc.getTime() - restoreTargetUtc.getTime()) / 1000));
  const rtoSeconds = Math.max(0, Math.round((restoreCompletedUtc.getTime() - restoreStartedUtc.getTime()) / 1000));
  const rpoPass = rpoSeconds <= rpoMaxMinutes * 60;
  const rtoPass = rtoSeconds <= rtoMaxMinutes * 60;

  return {
    rpoSeconds,
    rtoSeconds,
    rpoMaxSeconds: rpoMaxMinutes * 60,
    rtoMaxSeconds: rtoMaxMinutes * 60,
    rpoPass,
    rtoPass,
    passed: rpoPass && rtoPass,
  };
}

export function assertTrialBalancePayload(payload, expectedCurrency = 'EGP') {
  if (!payload || typeof payload !== 'object') {
    throw new Error('Trial balance payload is empty or invalid JSON.');
  }
  if (payload.currencyCode !== expectedCurrency) {
    throw new Error(`Trial balance currency mismatch: expected ${expectedCurrency}, got ${payload.currencyCode}.`);
  }
  const debits = Number(payload.totalDebitsMinorUnits);
  const credits = Number(payload.totalCreditsMinorUnits);
  if (!Number.isFinite(debits) || !Number.isFinite(credits)) {
    throw new Error('Trial balance totals are missing or non-numeric.');
  }
  if (debits !== credits) {
    throw new Error(`Trial balance imbalance detected: debits=${debits}, credits=${credits}.`);
  }
}

export function assertHealthPayload(statusCode, bodyText, endpointPath) {
  if (statusCode !== 200) {
    throw new Error(`Health endpoint ${endpointPath} returned HTTP ${statusCode}: ${bodyText}`);
  }
  const trimmed = bodyText.trim();
  if (trimmed === 'Healthy') {
    return;
  }
  let parsed;
  try {
    parsed = JSON.parse(trimmed);
  } catch {
    throw new Error(`Health endpoint ${endpointPath} returned unexpected non-Healthy body: ${trimmed}`);
  }
  if (parsed?.status !== 'Healthy') {
    throw new Error(`Health endpoint ${endpointPath} status is "${parsed?.status}", expected "Healthy".`);
  }
}

export function buildRestorePlan({ mode, resourceGroup, sourceServer, restoredServer, restoreTargetUtc, subnet = '', privateDnsZone = '' }) {
  const restoreIso = restoreTargetUtc.toISOString();
  if (mode === 'azure') {
    if (!resourceGroup || !sourceServer) {
      throw new Error('Azure mode requires --resource-group and --source-server.');
    }
    const targetName = restoredServer || `${sourceServer}-pitr`;
    return {
      provider: 'azure',
      command: [
        'az',
        'postgres',
        'flexible-server',
        'restore',
        '--resource-group',
        resourceGroup,
        '--name',
        targetName,
        '--source-server',
        sourceServer,
        '--restore-time',
        restoreIso,
        ...(subnet ? ['--subnet', subnet] : []),
        ...(privateDnsZone ? ['--private-dns-zone', privateDnsZone] : []),
      ],
      restoredServer: targetName,
      restoreTimeUtc: restoreIso,
    };
  }

  return {
    provider: 'local-docker',
    image: POSTGRES_IMAGE,
    restoreTimeUtc: restoreIso,
  };
}

function runCmd(cmd, args, { ignoreError = false, includeStderr = false } = {}) {
  try {
    if (includeStderr) {
      const res = spawnSync(cmd, args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
      return [res.stdout, res.stderr].filter(Boolean).join('\n').trim();
    }
    return execFileSync(cmd, args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
  } catch (err) {
    if (ignoreError) {
      return '';
    }
    const stderr = err.stderr ? String(err.stderr).trim() : err.message;
    throw new Error(`Command failed (${cmd} ${args.join(' ')}): ${stderr}`);
  }
}

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

async function waitUntil(fn, timeoutMs, intervalMs, label) {
  const deadline = Date.now() + timeoutMs;
  let lastErr;
  while (Date.now() < deadline) {
    try {
      const val = await fn();
      if (val) return val;
    } catch (err) {
      if (err?.fatal) {
        throw err;
      }
      lastErr = err;
    }
    await sleep(intervalMs);
  }
  throw new Error(`Timed out waiting for ${label}${lastErr ? `: ${lastErr.message}` : ''}`);
}

function execSql(containerName, sql) {
  return runCmd('docker', [
    'exec',
    containerName,
    'psql',
    '-U',
    'postgres',
    '-d',
    'orbit_market',
    '-tAc',
    sql,
  ]);
}

async function runHttpSmokeChecks(opts) {
  const results = [];
  const targets = [
    { name: 'api', baseUrl: opts.apiUrl },
    { name: 'worker', baseUrl: opts.workerUrl },
    { name: 'bff', baseUrl: opts.bffUrl },
  ].filter((t) => Boolean(t.baseUrl));

  for (const target of targets) {
    for (const path of ['/health/live', '/health/ready']) {
      const resp = await fetch(`${target.baseUrl}${path}`);
      const body = await resp.text();
      assertHealthPayload(resp.status, body, `${target.name}:${path}`);
      results.push({ check: `${target.name}${path}`, status: 'PASS', httpStatus: resp.status });
    }
  }

  if (opts.apiUrl) {
    const token = process.env[opts.authTokenEnv];
    if (!token) {
      results.push({
        check: 'api/trial-balance',
        status: 'SKIPPED',
        reason: `Environment variable ${opts.authTokenEnv} is not set.`,
      });
    } else {
      const url = `${opts.apiUrl}/api/v1/payments/ledger/trial-balance?currency=${encodeURIComponent(opts.currency)}`;
      const resp = await fetch(url, {
        headers: { Authorization: `Bearer ${token}` },
      });
      if (resp.status !== 200) {
        throw new Error(`Trial balance endpoint returned HTTP ${resp.status}: ${await resp.text()}`);
      }
      const payload = await resp.json();
      assertTrialBalancePayload(payload, opts.currency);
      results.push({
        check: 'api/trial-balance',
        status: 'PASS',
        totalDebitsMinorUnits: payload.totalDebitsMinorUnits,
        totalCreditsMinorUnits: payload.totalCreditsMinorUnits,
      });
    }
  }

  return results;
}

async function runLocalDockerDrill(opts) {
  const runId = Date.now().toString(36);
  const srcContainer = `orbit-pitr-src-${runId}`;
  const restoreContainer = `orbit-pitr-rst-${runId}`;
  const walVol = `orbit-pitr-wal-${runId}`;
  const baseVol = `orbit-pitr-base-${runId}`;
  const pgPassword = 'orbit_pitr_drill_pw';

  try {
    runCmd('docker', ['volume', 'create', walVol]);
    runCmd('docker', ['volume', 'create', baseVol]);

    runCmd('docker', [
      'run',
      '-d',
      '--name',
      srcContainer,
      '-e',
      `POSTGRES_PASSWORD=${pgPassword}`,
      '-e',
      'POSTGRES_DB=orbit_market',
      '-v',
      `${walVol}:/wal_archive`,
      '-v',
      `${baseVol}:/basebackup`,
      POSTGRES_IMAGE,
      'postgres',
      '-c',
      'wal_level=replica',
      '-c',
      'archive_mode=on',
      '-c',
      'archive_command=cp %p /wal_archive/%f',
      '-c',
      'archive_timeout=1',
      '-c',
      'max_wal_senders=4',
    ]);

    await waitUntil(
      () => runCmd('docker', ['exec', srcContainer, 'pg_isready', '-U', 'postgres', '-d', 'orbit_market'], { ignoreError: true }).includes('accepting connections'),
      45000,
      1000,
      'source PostgreSQL 18 readiness',
    );

    runCmd('docker', ['exec', '-u', 'root', srcContainer, 'chown', '-R', 'postgres:postgres', '/wal_archive', '/basebackup']);

    // Take base backup before seeding drill marker & ledger invariant rows
    runCmd('docker', [
      'exec',
      '-u',
      'postgres',
      srcContainer,
      'pg_basebackup',
      '-U',
      'postgres',
      '-D',
      '/basebackup',
      '-Ft',
      '-z',
      '-X',
      'stream',
    ]);

    execSql(
      srcContainer,
      `CREATE TABLE IF NOT EXISTS public._pitr_drill_markers (id text PRIMARY KEY, seeded_at timestamptz NOT NULL);
       CREATE SCHEMA IF NOT EXISTS payments;
       CREATE TABLE IF NOT EXISTS payments._drill_ledger_lines (id int PRIMARY KEY, currency text NOT NULL, debit_minor bigint NOT NULL, credit_minor bigint NOT NULL);
       INSERT INTO public._pitr_drill_markers (id, seeded_at) VALUES ('marker-${runId}', clock_timestamp());
       INSERT INTO payments._drill_ledger_lines (id, currency, debit_minor, credit_minor) VALUES (1, '${opts.currency}', 25000, 0), (2, '${opts.currency}', 0, 25000);`,
    );

    const markerIso = execSql(srcContainer, `SELECT to_char(clock_timestamp() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"');`);
    const markerUtc = new Date(markerIso);

    await sleep(1500);
    const targetIso = execSql(srcContainer, `SELECT to_char(clock_timestamp() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"');`);
    const restoreTargetUtc = new Date(targetIso);
    execSql(srcContainer, 'SELECT pg_switch_wal();');

    await sleep(1500);
    const faultIso = execSql(srcContainer, `SELECT to_char(clock_timestamp() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"');`);
    const faultUtc = new Date(faultIso);

    // Simulate accidental table drop + switch WAL so destructive WAL exists in archive
    execSql(srcContainer, 'DROP TABLE public._pitr_drill_markers; SELECT pg_switch_wal();');
    await sleep(1500);

    const restoreStartedUtc = new Date();
    const pgRestoreTarget = restoreTargetUtc.toISOString().replace('T', ' ').replace('Z', ' UTC');
    const recoveryScript = [
      'set -eu',
      'mkdir -p "$PGDATA"',
      'rm -rf "$PGDATA"/*',
      'tar -xzf /basebackup/base.tar.gz -C "$PGDATA"',
      'if [ -f /basebackup/pg_wal.tar.gz ]; then mkdir -p "$PGDATA/pg_wal" && tar -xzf /basebackup/pg_wal.tar.gz -C "$PGDATA/pg_wal"; fi',
      'touch "$PGDATA/recovery.signal"',
      `printf "restore_command = 'cp /wal_archive/%%f %%p'\\nrecovery_target_time = '%s'\\nrecovery_target_inclusive = 'true'\\nrecovery_target_action = 'promote'\\n" "${pgRestoreTarget}" >> "$PGDATA/postgresql.auto.conf"`,
      'chown -R postgres:postgres "$PGDATA"',
      'chmod 700 "$PGDATA"',
      'exec docker-entrypoint.sh postgres',
    ].join(' && ');

    runCmd('docker', [
      'run',
      '-d',
      '--name',
      restoreContainer,
      '--entrypoint',
      '/bin/sh',
      '-e',
      `POSTGRES_PASSWORD=${pgPassword}`,
      '-v',
      `${baseVol}:/basebackup:ro`,
      '-v',
      `${walVol}:/wal_archive:ro`,
      POSTGRES_IMAGE,
      '-c',
      recoveryScript,
    ]);

    await waitUntil(
      () => {
        const state = runCmd('docker', ['inspect', '-f', '{{.State.Running}}', restoreContainer], { ignoreError: true });
        if (state === 'false') {
          const logs = runCmd('docker', ['logs', restoreContainer], { ignoreError: true, includeStderr: true })
            || runCmd('docker', ['inspect', '-f', 'ExitCode={{.State.ExitCode}} Error={{.State.Error}}', restoreContainer], { ignoreError: true });
          const fatalErr = new Error(`Restore container exited prematurely: ${logs}`);
          fatalErr.fatal = true;
          throw fatalErr;
        }
        const inRecovery = runCmd(
          'docker',
          ['exec', restoreContainer, 'psql', '-U', 'postgres', '-d', 'orbit_market', '-tAc', 'SELECT pg_is_in_recovery();'],
          { ignoreError: true },
        );
        return inRecovery === 'f';
      },
      opts.rtoMaxMinutes * 60 * 1000,
      1000,
      'restored PostgreSQL 18 promotion',
    );
    const restoreCompletedUtc = new Date();

    const recoveredCount = Number(
      execSql(restoreContainer, `SELECT COUNT(*) FROM public._pitr_drill_markers WHERE id = 'marker-${runId}';`),
    );
    if (recoveredCount !== 1) {
      throw new Error(`Expected 1 recovered marker row, got ${recoveredCount}.`);
    }

    const ledgerBalance = execSql(
      restoreContainer,
      `SELECT COALESCE(SUM(debit_minor),0) || ':' || COALESCE(SUM(credit_minor),0) FROM payments._drill_ledger_lines WHERE currency = '${opts.currency}';`,
    );
    const [debits, credits] = ledgerBalance.split(':').map(Number);
    assertTrialBalancePayload(
      {
        currencyCode: opts.currency,
        totalDebitsMinorUnits: debits,
        totalCreditsMinorUnits: credits,
      },
      opts.currency,
    );

    const sla = evaluateRpoRto({
      restoreTargetUtc,
      faultUtc,
      restoreStartedUtc,
      restoreCompletedUtc,
      rpoMaxMinutes: opts.rpoMaxMinutes,
      rtoMaxMinutes: opts.rtoMaxMinutes,
    });
    const httpChecks = await runHttpSmokeChecks(opts);

    return {
      mode: 'local-docker',
      markerUtc: markerUtc.toISOString(),
      restoreTargetUtc: restoreTargetUtc.toISOString(),
      faultUtc: faultUtc.toISOString(),
      recoveredMarkerRows: recoveredCount,
      sqlTrialBalance: { currency: opts.currency, totalDebitsMinorUnits: debits, totalCreditsMinorUnits: credits },
      httpChecks,
      ...sla,
    };
  } finally {
    if (!opts.keepLocalContainers) {
      runCmd('docker', ['rm', '-f', srcContainer, restoreContainer], { ignoreError: true });
      runCmd('docker', ['volume', 'rm', '-f', walVol, baseVol], { ignoreError: true });
    }
  }
}

export function verifyRestoredAzureServer(opts, plan, { runCmdFn = runCmd } = {}) {
  const restoredHost = runCmdFn('az', ['postgres', 'flexible-server', 'show', '--resource-group', opts.resourceGroup, '--name', plan.restoredServer, '--query', 'fullyQualifiedDomainName', '-o', 'tsv']).trim();
  if (!restoredHost || restoredHost === opts.sourceServer || restoredHost.startsWith(`${opts.sourceServer}.`) || !restoredHost.startsWith(plan.restoredServer)) {
    throw new Error(`Invalid restored server host "${restoredHost}"; refusing live source/apiUrl-only verification.`);
  }
  const conn = `host=${restoredHost} port=5432 dbname=${opts.restoredDbName} user=${opts.restoredDbUser} sslmode=require`;
  const inRecovery = runCmdFn('psql', [conn, '-v', 'ON_ERROR_STOP=1', '-tAc', 'SELECT pg_is_in_recovery();']);
  if (inRecovery !== 'f') throw new Error(`Restored server ${restoredHost} is still in recovery (${inRecovery}).`);
  const [debits, credits] = runCmdFn('psql', [conn, '-v', 'ON_ERROR_STOP=1', '-v', `currency=${opts.currency}`, '-tAc', "SELECT COALESCE(SUM(debit_minor),0) || ':' || COALESCE(SUM(credit_minor),0) FROM payments.ledger_lines WHERE currency = :'currency';"]).split(':').map(Number);
  assertTrialBalancePayload({ currencyCode: opts.currency, totalDebitsMinorUnits: debits, totalCreditsMinorUnits: credits }, opts.currency);
  return { passed: true, restoredHost, sqlTrialBalance: { currency: opts.currency, totalDebitsMinorUnits: debits, totalCreditsMinorUnits: credits } };
}

export async function runAzureDrill(opts) {
  const faultUtc = opts.faultTimeUtc ? new Date(opts.faultTimeUtc) : new Date();
  const restoreTargetUtc = opts.restoreTimeUtc
    ? new Date(opts.restoreTimeUtc)
    : new Date(faultUtc.getTime() - 2 * 60 * 1000);

  const plan = buildRestorePlan({
    mode: 'azure',
    resourceGroup: opts.resourceGroup,
    sourceServer: opts.sourceServer,
    restoredServer: opts.restoredServer,
    restoreTargetUtc,
    subnet: opts.subnet,
    privateDnsZone: opts.privateDnsZone,
  });

  if (opts.dryRun) {
    const simulatedEnd = new Date(Date.now() + 1000);
    return {
      mode: 'azure',
      dryRun: true,
      plan,
      rpoSeconds: Math.round((faultUtc.getTime() - restoreTargetUtc.getTime()) / 1000),
      rtoMaxSeconds: opts.rtoMaxMinutes * 60,
      simulated: evaluateRpoRto({
        restoreTargetUtc,
        faultUtc,
        restoreStartedUtc: new Date(),
        restoreCompletedUtc: simulatedEnd,
        rpoMaxMinutes: opts.rpoMaxMinutes,
        rtoMaxMinutes: opts.rtoMaxMinutes,
      }),
    };
  }

  if (!opts.confirmDestructiveDrill) throw new Error('Azure non-dry-run PITR drill requires --confirm-destructive-drill.');

  const restoreStartedUtc = new Date();
  runCmd(plan.command[0], plan.command.slice(1));

  await waitUntil(
    () => {
      const state = runCmd(
        'az',
        [
          'postgres',
          'flexible-server',
          'show',
          '--resource-group',
          opts.resourceGroup,
          '--name',
          plan.restoredServer,
          '--query',
          'state',
          '-o',
          'tsv',
        ],
        { ignoreError: true },
      );
      return state === 'Ready';
    },
    opts.rtoMaxMinutes * 60 * 1000,
    10000,
    `Azure PostgreSQL Flexible Server ${plan.restoredServer} Ready`,
  );
  const restoreCompletedUtc = new Date();

  const sla = evaluateRpoRto({
    restoreTargetUtc,
    faultUtc,
    restoreStartedUtc,
    restoreCompletedUtc,
    rpoMaxMinutes: opts.rpoMaxMinutes,
    rtoMaxMinutes: opts.rtoMaxMinutes,
  });
  const restoredDbCheck = verifyRestoredAzureServer(opts, plan);
  const httpChecks = await runHttpSmokeChecks(opts);

  return {
    mode: 'azure',
    restoredServer: plan.restoredServer,
    restoredHost: restoredDbCheck.restoredHost,
    restoreTargetUtc: restoreTargetUtc.toISOString(),
    faultUtc: faultUtc.toISOString(),
    restoredDbCheck,
    httpChecks,
    ...sla,
    passed: sla.passed && restoredDbCheck.passed,
  };
}

async function main() {
  const opts = parseArgs(process.argv.slice(2));
  if (opts.help) {
    console.log(`Usage: node scripts/pitr-restore-drill.mjs [--mode local-docker|azure] [--dry-run] [--api-url URL]`);
    return;
  }

  if (opts.dryRun && opts.mode === 'local-docker') {
    const now = new Date();
    const plan = buildRestorePlan({ mode: 'local-docker', restoreTargetUtc: new Date(now.getTime() - 120000) });
    console.log(JSON.stringify({ mode: 'local-docker', dryRun: true, plan }, null, 2));
    return;
  }

  const report = opts.mode === 'azure' ? await runAzureDrill(opts) : await runLocalDockerDrill(opts);
  console.log(JSON.stringify(report, null, 2));

  if (report.passed === false) {
    process.exitCode = 1;
  }
}

const isEntrypoint = process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href;
if (isEntrypoint) {
  main().catch((err) => {
    console.error(`PITR drill failed: ${err.message}`);
    process.exit(1);
  });
}
