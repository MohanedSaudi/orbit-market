import http from 'k6/http';
import { check } from 'k6';
import { SharedArray } from 'k6/data';
import { Gauge, Trend } from 'k6/metrics';
import { API_ROOT, IS_SMOKE, buildThresholds, jsonHeaders, parseSeedJson, pick, safeJson } from '../lib/config.js';

const seedList = new SharedArray('orbit-peak-ads-seed', () => parseSeedJson(open(__ENV.SEED_FILE || './seed-peak.sample.json')));
const ADS_RPS = IS_SMOKE ? 10 : Number(__ENV.ADS_RPS || 1000);
const VERIFY_BUDGET_API = (__ENV.VERIFY_BUDGET_API || 'true').toLowerCase() !== 'false';
const auctionOverhead = new Trend('ads_auction_overhead_ms', true);
const budgetOverrun = new Gauge('ads_budget_overrun_minor');
const walletOverdraft = new Gauge('ads_wallet_overdraft_minor');
const clickExpected = http.expectedStatuses(200, 409, 422);

export const options = {
  scenarios: { ads_auction_burst: { executor: 'constant-arrival-rate', rate: ADS_RPS, timeUnit: '1s', duration: IS_SMOKE ? '15s' : (__ENV.DURATION || '5m'), preAllocatedVUs: IS_SMOKE ? 10 : 150, maxVUs: IS_SMOKE ? 25 : 800 } },
  thresholds: { ...buildThresholds({ read: true }), 'http_req_duration{type:ads_auction}': ['p(95)<30'], ads_auction_overhead_ms: ['p(95)<30'], ads_budget_overrun_minor: ['value==0'], ads_wallet_overdraft_minor: ['value==0'] },
};

export default function () {
  const seed = seedList[0];
  const q = pick(__ITER % 2 === 0 ? seed.arabicQueries : seed.englishQueries) || 'smartphone';
  const catId = pick(seed.categoryIds);
  const qs = `q=${encodeURIComponent(q)}${catId ? `&categoryId=${catId}` : ''}`;

  const slotRes = http.get(`${API_ROOT}/ads/sponsored-slots?${qs}&maxSlots=3`, { tags: { type: 'ads_auction', scenario: 'ads_auction_burst', endpoint: 'sponsored_slots' } });
  auctionOverhead.add(slotRes.timings.duration);
  const slots = safeJson(slotRes);
  check(slotRes, { 'ads slots 200': (r) => r.status === 200, 'ads slots array': () => Array.isArray(slots) });

  const searchRes = http.get(`${API_ROOT}/catalog/listings?${qs}&pageSize=20`, { tags: { type: 'read', scenario: 'ads_auction_burst', endpoint: 'search_with_sponsored' } });
  const searchBody = safeJson(searchRes);
  check(searchRes, { 'search with ads 200': (r) => r.status === 200, 'search items array': () => Array.isArray(searchBody?.items) });

  const slot = (Array.isArray(slots) && slots[0]) || searchBody?.sponsoredSlots?.[0];
  if (!slot?.clickToken) return;
  const sessionId = __ITER % 4 === 0 ? `dup-session-${__VU}` : `k6-ad-${__VU}-${__ITER}`;
  const clickRes = http.post(`${API_ROOT}/ads/clicks`, JSON.stringify({ clickToken: slot.clickToken, sessionId }), { headers: jsonHeaders({ csrf: false }), responseCallback: clickExpected, tags: { type: 'write', scenario: 'ads_auction_burst', endpoint: 'ad_click' } });
  check(clickRes, { 'ad click valid status': (r) => r.status === 200 || r.status === 409 || r.status === 422 });
}

export function teardown() {
  if (!VERIFY_BUDGET_API) return;
  let overrun = 0;
  let overdraft = 0;
  for (const store of seedList[0].adStores || []) {
    const headers = jsonHeaders({ token: store.bearerToken || __ENV.ADMIN_TOKEN || __ENV.BEARER_TOKEN || null, csrf: false });
    const cRes = http.get(`${API_ROOT}/ads/stores/${store.storeId}/campaigns`, { headers, tags: { type: 'read', endpoint: 'ads_campaigns_audit' } });
    const wRes = http.get(`${API_ROOT}/ads/stores/${store.storeId}/wallet`, { headers, tags: { type: 'read', endpoint: 'ads_wallet_audit' } });
    check(cRes, { 'ads campaigns audit 200': (r) => r.status === 200 });
    check(wRes, { 'ads wallet audit 200': (r) => r.status === 200 });
    for (const c of Array.isArray(safeJson(cRes)) ? safeJson(cRes) : []) overrun += Math.max(0, (c.dailyBudgetSpentMinorUnits || 0) - (c.dailyBudgetLimitMinorUnits || 0));
    const bal = safeJson(wRes)?.wallet?.balanceMinorUnits ?? 0;
    if (bal < 0) overdraft += -bal;
  }
  budgetOverrun.add(overrun);
  walletOverdraft.add(overdraft);
  check({ overrun, overdraft }, { 'zero ad budget overrun': (x) => x.overrun === 0, 'zero ad wallet overdraft': (x) => x.overdraft === 0 });
}
