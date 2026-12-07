#!/usr/bin/env node
/**
 * Orbit Market k6 R1 Baseline Load Suite runner & offline validator.
 *
 * Usage:
 *   node tests/Load/k6/run.mjs --validate
 *   node tests/Load/k6/run.mjs --suite browse|login|checkout|all --profile smoke|baseline [--docker]
 */
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { execFileSync, spawnSync } from 'node:child_process';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const SUITES = {
  browse: { file: 'browse-search.js', requiredThresholds: ['http_req_duration{type:read}', 'http_req_failed'] },
  login: {
    file: 'login-storm.js',
    requiredThresholds: ['http_req_duration{type:read}', 'http_req_duration{type:write}', 'http_req_failed'],
  },
  checkout: {
    file: 'checkout-soak.js',
    requiredThresholds: [
      'http_req_duration{type:read}',
      'http_req_duration{type:write}',
      'http_req_duration{type:checkout}',
      'http_req_failed',
    ],
  },
};

const args = process.argv.slice(2);
const validateOnly = args.includes('--validate');
const useDocker = args.includes('--docker');
const suiteArg = readFlag('--suite', 'all');
const profileArg = readFlag('--profile', 'smoke');

function readFlag(name, fallback) {
  const idx = args.indexOf(name);
  return idx !== -1 && args[idx + 1] ? args[idx + 1] : fallback;
}

function assert(condition, message) {
  if (!condition) {
    throw new Error(message);
  }
}

async function validateScripts() {
  const seedPath = path.join(__dirname, 'seed-data.sample.json');
  const seed = JSON.parse(fs.readFileSync(seedPath, 'utf8'));
  const distinctStores = new Set((seed.multiVendorSkus || []).map((s) => s.storeId));
  assert(distinctStores.size >= 2, 'seed-data.sample.json must include >= 2 distinct vendor storeIds.');
  assert(Array.isArray(seed.arabicQueries) && seed.arabicQueries.length >= 4, 'seed must include Arabic queries.');
  assert(Array.isArray(seed.buyers) && seed.buyers.length >= 1, 'seed must include buyer entries.');

  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'orbit-k6-validate-'));
  try {
    fs.mkdirSync(path.join(tmpDir, 'lib'), { recursive: true });
    fs.writeFileSync(
      path.join(tmpDir, 'k6.stub.mjs'),
      `export function check(val, checks) {
         for (const fn of Object.values(checks)) { fn(val); }
         return true;
       }
       export function sleep() {}`,
    );
    fs.writeFileSync(
      path.join(tmpDir, 'k6-data.stub.mjs'),
      `export class SharedArray { constructor(_name, fn) { return fn(); } }`,
    );
    fs.writeFileSync(
      path.join(tmpDir, 'k6-http.stub.mjs'),
      `const mockRes = (url) => {
         if (url.includes('/bff/login')) {
           return { status: 200, body: '<form id="kc-form-login" action="http://kc.local/auth"></form>', json: () => null };
         }
         if (url.includes('/bff/logout')) return { status: 204, body: '', json: () => null };
         if (url.includes('/bff/user')) return { status: 200, body: '{"sub":"u1"}', json: () => ({ sub: 'u1' }) };
         if (url.includes('/ordering/checkout') && !url.endsWith('/og-1')) {
           return { status: 202, body: '{}', json: () => ({ orderGroupId: 'og-1', paymentIntentId: 'pi-1' }) };
         }
         if (url.includes('/ordering/checkout/og-1')) {
           return { status: 200, body: '{}', json: () => ({ orderGroupId: 'og-1', step: 'PaymentInitiated' }) };
         }
         if (url.includes('/ordering/cart')) {
           return { status: 200, body: '{}', json: () => ({ items: [{ skuId: 'a' }, { skuId: 'b' }] }) };
         }
         if (url.includes('/catalog/listings/')) {
           return { status: 200, body: '{}', json: () => ({ listing: { listingId: 'l-1' } }) };
         }
         return { status: 200, body: '{}', json: () => ({ items: [{ productId: 'l-1', categoryId: 'c-1' }], hasMore: true, nextCursor: 'cur1' }) };
       };
       export default {
         get: (url) => mockRes(url),
         post: (url) => mockRes(url),
         cookieJar: () => ({ clear: () => {} }),
       };`,
    );

    fs.copyFileSync(path.join(__dirname, 'lib', 'config.js'), path.join(tmpDir, 'lib', 'config.mjs'));

    globalThis.__ENV = { PROFILE: 'baseline' };
    globalThis.__VU = 1;
    globalThis.__ITER = 0;
    globalThis.open = (relPath) => fs.readFileSync(path.resolve(__dirname, relPath), 'utf8');

    for (const [name, meta] of Object.entries(SUITES)) {
      const src = fs.readFileSync(path.join(__dirname, meta.file), 'utf8');
      const rewritten = src
        .replaceAll("from 'k6/http'", "from './k6-http.stub.mjs'")
        .replaceAll("from 'k6/data'", "from './k6-data.stub.mjs'")
        .replaceAll("from 'k6'", "from './k6.stub.mjs'")
        .replaceAll("from './lib/config.js'", "from './lib/config.mjs'");

      const tempScript = path.join(tmpDir, meta.file.replace(/\.js$/, '.mjs'));
      fs.writeFileSync(tempScript, rewritten);

      const mod = await import(pathToFileURL(tempScript).href);
      assert(mod.options && typeof mod.options === 'object', `${meta.file}: missing options export`);
      assert(mod.options.scenarios && Object.keys(mod.options.scenarios).length > 0, `${meta.file}: missing scenarios`);
      assert(typeof mod.default === 'function', `${meta.file}: missing default function export`);

      for (const key of meta.requiredThresholds) {
        assert(
          Array.isArray(mod.options.thresholds?.[key]) && mod.options.thresholds[key].length > 0,
          `${meta.file}: missing required threshold "${key}"`,
        );
      }

      if (name === 'browse') {
        assert(mod.options.scenarios.browse_search.rate === 1500, 'browse-search.js baseline rate must default to 1500 RPS');
        assert(mod.options.thresholds['http_req_duration{type:read}'].includes('p(95)<150'), 'browse read p95 gate mismatch');
      }
      if (name === 'checkout') {
        assert(
          mod.options.thresholds['http_req_duration{type:checkout}'].includes('p(95)<2000'),
          'checkout p95 gate mismatch',
        );
      }

      const setupData = typeof mod.setup === 'function' ? mod.setup() : undefined;
      mod.default(setupData);
      console.log(`[PASS] ${meta.file}: syntax, scenarios, thresholds, and dry-run OK`);
    }
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
}

function hasNativeK6() {
  const res = spawnSync('k6', ['version'], { stdio: 'ignore' });
  return res.status === 0;
}

function runSuite(suiteName) {
  const meta = SUITES[suiteName];
  assert(meta, `Unknown suite "${suiteName}". Use browse, login, checkout, or all.`);

  const env = { ...process.env, PROFILE: profileArg };
  console.log(`\nRunning k6 suite "${suiteName}" (${meta.file}) with PROFILE=${profileArg}...`);

  if (!useDocker && hasNativeK6()) {
    execFileSync('k6', ['run', path.join(__dirname, meta.file)], { cwd: __dirname, env, stdio: 'inherit' });
    return;
  }

  const dockerEnvFlags = ['PROFILE', 'BASE_URL', 'BFF_URL', 'ORIGIN', 'USE_BFF', 'API_PREFIX', 'AUTH_MODE', 'BEARER_TOKEN', 'SEED_FILE', 'TARGET_RPS', 'DURATION', 'LOGIN_PEAK_RPS', 'SOAK_RPS', 'SOAK_DURATION']
    .filter((k) => env[k])
    .flatMap((k) => ['-e', `${k}=${env[k]}`]);

  execFileSync(
    'docker',
    ['run', '--rm', '-v', `${__dirname}:/scripts:ro`, '-w', '/scripts', ...dockerEnvFlags, 'grafana/k6:latest', 'run', `/scripts/${meta.file}`],
    { cwd: __dirname, stdio: 'inherit' },
  );
}

if (validateOnly) {
  await validateScripts();
  console.log('\nALL K6 LOAD SUITE VALIDATIONS PASSED.');
  process.exit(0);
}

const targetSuites = suiteArg === 'all' ? Object.keys(SUITES) : [suiteArg];
for (const name of targetSuites) {
  runSuite(name);
}
