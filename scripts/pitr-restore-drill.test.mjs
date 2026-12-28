import test from 'node:test';
import assert from 'node:assert/strict';

import {
  DEFAULT_RPO_MAX_MINUTES,
  DEFAULT_RTO_MAX_MINUTES,
  assertHealthPayload,
  assertTrialBalancePayload,
  buildRestorePlan,
  computeRestoreTargetUtc,
  evaluateRpoRto,
  parseArgs,
  runAzureDrill,
  verifyRestoredAzureServer,
} from './pitr-restore-drill.mjs';

test('parseArgs sets safe R1 defaults for local-docker mode', () => {
  const opts = parseArgs([]);
  assert.equal(opts.mode, 'local-docker');
  assert.equal(opts.rpoMaxMinutes, DEFAULT_RPO_MAX_MINUTES);
  assert.equal(opts.rtoMaxMinutes, DEFAULT_RTO_MAX_MINUTES);
  assert.equal(opts.rpoMaxMinutes, 5);
  assert.equal(opts.rtoMaxMinutes, 30);
  assert.equal(opts.dryRun, false);
  assert.equal(opts.currency, 'EGP');
  assert.equal(opts.authTokenEnv, 'ORBIT_FINANCE_TOKEN');
});

test('parseArgs parses azure staging flags and overrides', () => {
  const opts = parseArgs([
    '--mode',
    'azure',
    '--resource-group',
    'rg-orbit-staging-mena',
    '--source-server',
    'psql-orbit-staging-mena',
    '--restored-server',
    'psql-orbit-staging-restore',
    '--api-url',
    'https://staging-api.orbitmarket.example',
    '--rpo-max-minutes',
    '4',
    '--rto-max-minutes',
    '25',
    '--confirm-destructive-drill',
    '--dry-run',
  ]);

  assert.equal(opts.mode, 'azure');
  assert.equal(opts.resourceGroup, 'rg-orbit-staging-mena');
  assert.equal(opts.sourceServer, 'psql-orbit-staging-mena');
  assert.equal(opts.restoredServer, 'psql-orbit-staging-restore');
  assert.equal(opts.apiUrl, 'https://staging-api.orbitmarket.example');
  assert.equal(opts.rpoMaxMinutes, 4);
  assert.equal(opts.rtoMaxMinutes, 25);
  assert.equal(opts.confirmDestructiveDrill, true);
  assert.equal(opts.dryRun, true);
});

test('parseArgs rejects unsupported mode or non-positive SLA bounds', () => {
  assert.throws(() => parseArgs(['--mode', 'invalid']), /mode/i);
  assert.throws(() => parseArgs(['--rpo-max-minutes', '0']), /rpo/i);
  assert.throws(() => parseArgs(['--rto-max-minutes', '-5']), /rto/i);
});

test('computeRestoreTargetUtc picks a timestamp <= 5m before fault', () => {
  const markerUtc = new Date('2026-12-07T12:00:00.000Z');
  const faultUtc = new Date('2026-12-07T12:02:00.000Z');
  const targetUtc = computeRestoreTargetUtc(markerUtc, faultUtc);

  assert.ok(targetUtc >= markerUtc);
  assert.ok(targetUtc < faultUtc);
  assert.ok(faultUtc.getTime() - targetUtc.getTime() <= 5 * 60 * 1000);
});

test('evaluateRpoRto passes when RPO <= 5m and RTO <= 30m', () => {
  const result = evaluateRpoRto({
    restoreTargetUtc: new Date('2026-12-07T12:01:00.000Z'),
    faultUtc: new Date('2026-12-07T12:04:00.000Z'), // 180s RPO
    restoreStartedUtc: new Date('2026-12-07T12:04:05.000Z'),
    restoreCompletedUtc: new Date('2026-12-07T12:14:05.000Z'), // 600s RTO
    rpoMaxMinutes: 5,
    rtoMaxMinutes: 30,
  });

  assert.equal(result.rpoSeconds, 180);
  assert.equal(result.rtoSeconds, 600);
  assert.equal(result.rpoPass, true);
  assert.equal(result.rtoPass, true);
  assert.equal(result.passed, true);
});

test('evaluateRpoRto fails when RPO > 5m or RTO > 30m', () => {
  const rpoBreach = evaluateRpoRto({
    restoreTargetUtc: new Date('2026-12-07T12:00:00.000Z'),
    faultUtc: new Date('2026-12-07T12:06:00.000Z'), // 360s > 300s
    restoreStartedUtc: new Date('2026-12-07T12:06:05.000Z'),
    restoreCompletedUtc: new Date('2026-12-07T12:08:05.000Z'),
    rpoMaxMinutes: 5,
    rtoMaxMinutes: 30,
  });
  assert.equal(rpoBreach.rpoPass, false);
  assert.equal(rpoBreach.passed, false);

  const rtoBreach = evaluateRpoRto({
    restoreTargetUtc: new Date('2026-12-07T12:03:00.000Z'),
    faultUtc: new Date('2026-12-07T12:04:00.000Z'),
    restoreStartedUtc: new Date('2026-12-07T12:04:05.000Z'),
    restoreCompletedUtc: new Date('2026-12-07T12:35:05.000Z'), // 1860s > 1800s
    rpoMaxMinutes: 5,
    rtoMaxMinutes: 30,
  });
  assert.equal(rtoBreach.rtoPass, false);
  assert.equal(rtoBreach.passed, false);
});

test('assertTrialBalancePayload validates balanced EGP debits and credits', () => {
  assert.doesNotThrow(() =>
    assertTrialBalancePayload(
      {
        asOfUtc: '2026-12-07T12:15:00Z',
        currencyCode: 'EGP',
        totalDebitsMinorUnits: 125000,
        totalCreditsMinorUnits: 125000,
        lines: [],
      },
      'EGP',
    ),
  );

  assert.throws(
    () =>
      assertTrialBalancePayload(
        {
          currencyCode: 'EGP',
          totalDebitsMinorUnits: 125000,
          totalCreditsMinorUnits: 120000,
          lines: [],
        },
        'EGP',
      ),
    /imbalance|mismatch/i,
  );

  assert.throws(
    () =>
      assertTrialBalancePayload(
        {
          currencyCode: 'USD',
          totalDebitsMinorUnits: 100,
          totalCreditsMinorUnits: 100,
        },
        'EGP',
      ),
    /currency/i,
  );
});

test('assertHealthPayload accepts Healthy 200 payload and rejects Unhealthy', () => {
  assert.doesNotThrow(() => assertHealthPayload(200, JSON.stringify({ status: 'Healthy' }), '/health/ready'));
  assert.doesNotThrow(() => assertHealthPayload(200, 'Healthy', '/health/live'));
  assert.throws(() => assertHealthPayload(503, JSON.stringify({ status: 'Unhealthy' }), '/health/ready'), /503/);
  assert.throws(() => assertHealthPayload(200, JSON.stringify({ status: 'Degraded' }), '/health/ready'), /Healthy/i);
});

test('buildRestorePlan constructs azure CLI restore command and requires staging params', () => {
  assert.throws(
    () =>
      buildRestorePlan({
        mode: 'azure',
        resourceGroup: '',
        sourceServer: '',
        restoredServer: '',
        restoreTargetUtc: new Date('2026-12-07T12:00:00.000Z'),
      }),
    /resource-group|source-server/i,
  );

  const plan = buildRestorePlan({
    mode: 'azure',
    resourceGroup: 'rg-orbit-staging-mena',
    sourceServer: 'psql-orbit-staging-mena',
    restoredServer: 'psql-orbit-staging-restore',
    restoreTargetUtc: new Date('2026-12-07T12:00:00.000Z'),
  });

  assert.equal(plan.provider, 'azure');
  assert.deepEqual(plan.command, [
    'az',
    'postgres',
    'flexible-server',
    'restore',
    '--resource-group',
    'rg-orbit-staging-mena',
    '--name',
    'psql-orbit-staging-restore',
    '--source-server',
    'psql-orbit-staging-mena',
    '--restore-time',
    '2026-12-07T12:00:00.000Z',
  ]);
});

test('runAzureDrill requires --confirm-destructive-drill in non-dry-run mode', async () => {
  await assert.rejects(() => runAzureDrill(parseArgs(['--mode', 'azure', '--resource-group', 'rg-1', '--source-server', 'psql-src'])), /--confirm-destructive-drill/i);
});
test('parseArgs and buildRestorePlan include --subnet and --private-dns-zone when provided', () => {
  const opts = parseArgs(['--mode', 'azure', '--resource-group', 'rg-1', '--source-server', 'psql-src', '--subnet', '/subs/1/subnets/pg', '--private-dns-zone', '/subs/1/zones/pg']);
  assert.deepEqual(buildRestorePlan({ ...opts, restoreTargetUtc: new Date('2026-12-07T12:00:00.000Z') }).command.slice(-4), ['--subnet', '/subs/1/subnets/pg', '--private-dns-zone', '/subs/1/zones/pg']);
});
test('verifyRestoredAzureServer targets restored host and rejects live source/apiUrl-only pass', () => {
  const opts = parseArgs(['--mode', 'azure', '--resource-group', 'rg-1', '--source-server', 'psql-src', '--restored-server', 'psql-rst', '--api-url', 'https://live-api.orbit.example']);
  assert.throws(() => verifyRestoredAzureServer(opts, { restoredServer: 'psql-rst' }, { runCmdFn: () => 'psql-src.postgres.database.azure.com' }), /restored.*host|source/i);
  const calls = [];
  const res = verifyRestoredAzureServer(opts, { restoredServer: 'psql-rst' }, { runCmdFn: (cmd, args) => { calls.push([cmd, ...args].join(' ')); return cmd === 'az' ? 'psql-rst.postgres.database.azure.com' : (args.at(-1).includes('pg_is_in_recovery') ? 'f' : '25000:25000'); } });
  assert.ok(res.passed && res.restoredHost === 'psql-rst.postgres.database.azure.com' && calls.some((c) => c.includes('psql') && c.includes('psql-rst.postgres.database.azure.com')));
});
