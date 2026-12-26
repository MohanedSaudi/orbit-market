#!/usr/bin/env node
// Orbit Market k6 R2 MENA Peak Load Suite validator & runner (ORB-119).
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { execFileSync, spawnSync } from 'node:child_process';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const k6Root = path.resolve(__dirname, '..');
const SUITES = {
  burst: { file: 'burst-read.js', req: ['http_req_duration{type:read}', 'http_req_failed'] },
  flash: { file: 'flash-sale.js', req: ['http_req_duration{type:checkout}', 'flash_oversell_units', 'flash_negative_bucket_count', 'flash_unexpected_errors', 'http_req_failed'] },
  ads: { file: 'ads-auction.js', req: ['ads_auction_overhead_ms', 'http_req_duration{type:ads_auction}', 'http_req_duration{type:read}', 'ads_budget_overrun_minor', 'ads_wallet_overdraft_minor', 'http_req_failed'] },
  soak: { file: 'checkout-soak-4h.js', req: ['http_req_duration{type:read}', 'http_req_duration{type:write}', 'http_req_duration{type:checkout}', 'http_req_failed'] },
};
const args = process.argv.slice(2);
const flag = (k, d) => (args.indexOf(k) !== -1 && args[args.indexOf(k) + 1] ? args[args.indexOf(k) + 1] : d);
const ok = (c, m) => { if (!c) throw new Error(m); };

async function validateScripts() {
  const seed = JSON.parse(fs.readFileSync(path.join(__dirname, 'seed-peak.sample.json'), 'utf8'));
  ok(new Set((seed.multiVendorSkus || []).map((s) => s.storeId)).size >= 2 && seed.flashSale?.skuId && seed.adStores?.length >= 1, 'invalid seed-peak.sample.json');
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'orbit-k6-peak-'));
  try {
    fs.mkdirSync(path.join(tmp, 'lib'), { recursive: true }); fs.mkdirSync(path.join(tmp, 'peak-mena'), { recursive: true });
    fs.copyFileSync(path.join(k6Root, 'lib', 'config.js'), path.join(tmp, 'lib', 'config.mjs'));
    fs.writeFileSync(path.join(tmp, 'peak-mena', 'k6.stub.mjs'), 'export const check = (v, c) => { Object.values(c).forEach((f) => f(v)); return true; }; export const sleep = () => {};');
    fs.writeFileSync(path.join(tmp, 'peak-mena', 'k6-data.stub.mjs'), 'export class SharedArray { constructor(_n, f) { return f(); } }');
    fs.writeFileSync(path.join(tmp, 'peak-mena', 'k6-metrics.stub.mjs'), 'class M { constructor(n) { this.n = n; } add(v) { (globalThis.__k6Metrics[this.n] ||= []).push(v); } } export { M as Counter, M as Gauge, M as Rate, M as Trend };');
    fs.writeFileSync(path.join(tmp, 'peak-mena', 'k6-http.stub.mjs'),
      `const mk = (s, d, h = {}, dur = 12) => ({ status: s, headers: h, timings: { duration: dur }, body: JSON.stringify(d), json: () => d });
       const mock = (u) => { const f = globalThis.__mockFault;
         if (u.includes('/inventory/flash-sales/')) return mk(200, f === 'oversell' ? { totalAllocated: 100, bucketCount: 16, buckets: [{ allocated: 50, reserved: 60, committed: 0, available: -10 }, { allocated: 50, reserved: 50, committed: 0, available: 0 }] } : { totalAllocated: 100, bucketCount: 16, buckets: [{ allocated: 50, reserved: 50, committed: 0, available: 0 }, { allocated: 50, reserved: 30, committed: 10, available: 10 }] });
         if (u.includes('/ads/sponsored-slots')) return mk(200, [{ campaignId: 'c1', clickToken: 'tok-1' }], {}, 8);
         if (u.includes('/ads/clicks')) return mk(200, { accepted: true, charged: true });
         if (u.includes('/ads/stores/') && u.endsWith('/campaigns')) return mk(200, [{ dailyBudgetLimitMinorUnits: 1000, dailyBudgetSpentMinorUnits: f === 'ad_overrun' ? 1250 : 900 }]);
         if (u.includes('/ads/stores/') && u.endsWith('/wallet')) return mk(200, { wallet: { balanceMinorUnits: f === 'ad_overrun' ? -50 : 500 } });
         if (u.includes('/ordering/checkout/og-1')) return mk(200, { orderGroupId: 'og-1' });
         if (u.includes('/ordering/checkout')) return mk(202, { orderGroupId: 'og-1', paymentIntentId: 'pi-1' });
         if (u.includes('/ordering/cart')) return mk(200, { items: [{ skuId: 'a' }, { skuId: 'b' }] });
         return mk(200, { items: [{ productId: 'l-1' }], listing: { listingId: 'l-1' }, sponsoredSlots: [{ clickToken: 'tok-1' }] }, { 'cf-cache-status': 'HIT' });
       }; export default { get: (u) => mock(u), post: (u) => mock(u), expectedStatuses: (...s) => s };`);
    Object.assign(globalThis, { __ENV: { PROFILE: 'peak' }, __VU: 1, __ITER: 0, __k6Metrics: {}, __mockFault: null, open: (p) => fs.readFileSync(path.resolve(__dirname, p), 'utf8') });
    for (const [name, meta] of Object.entries(SUITES)) {
      const src = fs.readFileSync(path.join(__dirname, meta.file), 'utf8')
        .replaceAll("from 'k6/http'", "from './k6-http.stub.mjs'").replaceAll("from 'k6/data'", "from './k6-data.stub.mjs'")
        .replaceAll("from 'k6/metrics'", "from './k6-metrics.stub.mjs'").replaceAll("from 'k6'", "from './k6.stub.mjs'").replaceAll("from '../lib/config.js'", "from '../lib/config.mjs'");
      const out = path.join(tmp, 'peak-mena', meta.file.replace(/\.js$/, '.mjs')); fs.writeFileSync(out, src);
      const mod = await import(pathToFileURL(out).href);
      ok(mod.options?.scenarios && typeof mod.default === 'function', `${meta.file}: invalid exports`);
      for (const k of meta.req) ok(Array.isArray(mod.options.thresholds?.[k]) && mod.options.thresholds[k].length > 0, `${meta.file}: missing threshold ${k}`);
      if (name === 'burst') ok(mod.options.scenarios.burst_read_20k?.stages?.some((s) => s.target >= 20000), 'burst-read must reach >=20000 RPS');
      if (name === 'ads') ok(mod.options.thresholds.ads_auction_overhead_ms.includes('p(95)<30'), 'ads overhead threshold must be p(95)<30');
      if (name === 'soak') ok(mod.options.scenarios.checkout_soak_4h?.duration === '4h', 'checkout-soak-4h must default to 4h');
      globalThis.__k6Metrics = {}; globalThis.__mockFault = null;
      const setupData = typeof mod.setup === 'function' ? mod.setup() : undefined;
      mod.default(setupData); if (typeof mod.teardown === 'function') mod.teardown(setupData);
      if (name === 'flash') {
        ok(globalThis.__k6Metrics.flash_oversell_units?.at(-1) === 0, 'healthy flash teardown must record 0 oversell');
        globalThis.__k6Metrics = {}; globalThis.__mockFault = 'oversell'; mod.teardown(setupData);
        ok(globalThis.__k6Metrics.flash_oversell_units?.at(-1) > 0 && globalThis.__k6Metrics.flash_negative_bucket_count?.at(-1) > 0, 'oversell fault must be detected');
      }
      if (name === 'ads') {
        ok(globalThis.__k6Metrics.ads_budget_overrun_minor?.at(-1) === 0 && globalThis.__k6Metrics.ads_wallet_overdraft_minor?.at(-1) === 0, 'healthy ads teardown must record 0 overruns');
        globalThis.__k6Metrics = {}; globalThis.__mockFault = 'ad_overrun'; mod.teardown(setupData);
        ok(globalThis.__k6Metrics.ads_budget_overrun_minor?.at(-1) > 0 && globalThis.__k6Metrics.ads_wallet_overdraft_minor?.at(-1) > 0, 'ad overrun must be detected');
      }
      console.log(`[PASS] ${meta.file}: contract, thresholds, dry-run & invariant checks OK`);
    }
  } finally { fs.rmSync(tmp, { recursive: true, force: true }); }
}

if (args.includes('--validate')) { await validateScripts(); console.log('\nALL PEAK MENA K6 VALIDATIONS PASSED.'); process.exit(0); }
const profile = flag('--profile', 'smoke'); const suiteArg = flag('--suite', 'all');
const native = !args.includes('--docker') && spawnSync('k6', ['version'], { stdio: 'ignore' }).status === 0;
const envKeys = ['PROFILE', 'BASE_URL', 'CDN_URL', 'BFF_URL', 'ORIGIN', 'USE_BFF', 'API_PREFIX', 'BEARER_TOKEN', 'ADMIN_TOKEN', 'SEED_FILE', 'SUSTAINED_RPS', 'PEAK_RPS', 'FLASH_RPS', 'ADS_RPS', 'SOAK_RPS', 'SOAK_DURATION', 'REQUIRE_CDN_HIT', 'VERIFY_BUDGET_API'];
for (const name of (suiteArg === 'all' ? Object.keys(SUITES) : [suiteArg])) {
  const meta = SUITES[name]; ok(meta, `Unknown suite "${name}". Use burst, flash, ads, soak, or all.`);
  const env = { ...process.env, PROFILE: profile };
  if (native) execFileSync('k6', ['run', path.join(__dirname, meta.file)], { cwd: __dirname, env, stdio: 'inherit' });
  else execFileSync('docker', ['run', '--rm', '-v', `${k6Root}:/scripts:ro`, '-w', '/scripts/peak-mena', ...envKeys.filter((k) => env[k]).flatMap((k) => ['-e', `${k}=${env[k]}`]), 'grafana/k6:latest', 'run', `/scripts/peak-mena/${meta.file}`], { cwd: __dirname, stdio: 'inherit' });
}
