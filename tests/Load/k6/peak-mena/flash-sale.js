import http from 'k6/http';
import { check } from 'k6';
import { SharedArray } from 'k6/data';
import { Counter, Gauge } from 'k6/metrics';
import { API_ROOT, IS_SMOKE, buildThresholds, jsonHeaders, makeIdempotencyKey, parseSeedJson, pick, safeJson } from '../lib/config.js';

const seedList = new SharedArray('orbit-peak-flash-seed', () => parseSeedJson(open(__ENV.SEED_FILE || './seed-peak.sample.json')));
const FLASH_RPS = IS_SMOKE ? 10 : Number(__ENV.FLASH_RPS || 500);
const accepted = new Counter('flash_checkout_accepted');
const rejected = new Counter('flash_checkout_rejected_409');
const unexpected = new Counter('flash_unexpected_errors');
const oversellUnits = new Gauge('flash_oversell_units');
const negativeBuckets = new Counter('flash_negative_bucket_count');
const flashExpected = http.expectedStatuses(200, 202, 409, 422);
const STAGES = IS_SMOKE ? [{ duration: '10s', target: FLASH_RPS }] : [{ duration: '10s', target: FLASH_RPS }, { duration: '50s', target: FLASH_RPS }, { duration: '15s', target: 0 }];

export const options = {
  scenarios: { flash_sale_drop: { executor: 'ramping-arrival-rate', startRate: IS_SMOKE ? 5 : 100, timeUnit: '1s', preAllocatedVUs: IS_SMOKE ? 10 : 200, maxVUs: IS_SMOKE ? 25 : 1000, stages: STAGES } },
  thresholds: { ...buildThresholds({ read: false, checkout: true }), flash_oversell_units: ['value==0'], flash_negative_bucket_count: ['count==0'], flash_unexpected_errors: ['count==0'] },
};

const getFlashState = (skuId, token) => {
  const res = http.get(`${API_ROOT}/inventory/flash-sales/${skuId}`, { headers: jsonHeaders({ token, csrf: false }), tags: { type: 'read', scenario: 'flash_sale_drop', endpoint: 'flash_sale_state' } });
  return { res, body: safeJson(res) };
};

export function setup() {
  const seed = seedList[0];
  const token = __ENV.ADMIN_TOKEN || __ENV.BEARER_TOKEN || seed.buyers?.[0]?.bearerToken || null;
  const { body } = getFlashState(seed.flashSale.skuId, token);
  return { ...seed.flashSale, token, totalAllocated: body?.totalAllocated ?? 0, bucketCount: body?.bucketCount ?? 0 };
}

export default function (data) {
  const buyer = pick(seedList[0].buyers, __VU + __ITER);
  const token = buyer?.bearerToken || __ENV.BEARER_TOKEN || null;
  http.post(`${API_ROOT}/ordering/cart/items`, JSON.stringify({ skuId: data.skuId, storeId: data.storeId, quantity: 1 }), { headers: jsonHeaders({ token }), responseCallback: flashExpected, tags: { type: 'write', scenario: 'flash_sale_drop', endpoint: 'flash_cart_add' } });
  const payload = JSON.stringify({ paymentMethod: 'Meeza', shippingAddress: { recipientName: buyer?.displayName || 'Flash Buyer', phone: buyer?.phone || '+201001234567', line1: '10 Nasr City', city: 'Cairo', governorateCode: 'CAI', postalCode: '11765', countryCode: 'EG' } });
  const res = http.post(`${API_ROOT}/ordering/checkout`, payload, { headers: jsonHeaders({ token, extra: { 'Idempotency-Key': makeIdempotencyKey('k6-flash', __VU, __ITER) } }), responseCallback: flashExpected, tags: { type: 'checkout', scenario: 'flash_sale_drop', endpoint: 'flash_checkout' } });
  if (res.status === 202) accepted.add(1);
  else if (res.status === 409 || res.status === 422) rejected.add(1);
  else unexpected.add(1);
}

export function teardown(data) {
  const { res, body } = getFlashState(data.skuId, data.token);
  if (res.status !== 200) unexpected.add(1);
  const buckets = Array.isArray(body?.buckets) ? body.buckets : [];
  const used = buckets.reduce((sum, b) => sum + (b.reserved || 0) + (b.committed || 0), 0);
  const neg = buckets.filter((b) => (b.available ?? 0) < 0 || ((b.reserved || 0) + (b.committed || 0)) > (b.allocated ?? 0)).length;
  const oversell = Math.max(0, used - (body?.totalAllocated ?? data.totalAllocated));
  oversellUnits.add(oversell);
  negativeBuckets.add(neg);
  check(res, { 'flash teardown 200': (r) => r.status === 200, 'sharded buckets active': () => (body?.bucketCount || 0) >= 2, 'zero oversell': () => oversell === 0 && neg === 0 });
}
