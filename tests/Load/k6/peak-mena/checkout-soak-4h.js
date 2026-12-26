import http from 'k6/http';
import { check } from 'k6';
import { SharedArray } from 'k6/data';
import { API_ROOT, IS_SMOKE, buildThresholds, jsonHeaders, makeIdempotencyKey, parseSeedJson, pick, safeJson } from '../lib/config.js';

const seedList = new SharedArray('orbit-peak-soak-seed', () => parseSeedJson(open(__ENV.SEED_FILE || './seed-peak.sample.json')));
const SOAK_RPS = IS_SMOKE ? 1 : Number(__ENV.SOAK_RPS || 50);
const SOAK_DURATION = IS_SMOKE ? '15s' : (__ENV.SOAK_DURATION || '4h');
const METHODS = ['Card', 'Meeza', 'MobileWallet'];
const GOVS = [{ city: 'Cairo', governorateCode: 'CAI' }, { city: 'Giza', governorateCode: 'GIZ' }, { city: 'Alexandria', governorateCode: 'ALX' }];

export const options = {
  scenarios: { checkout_soak_4h: { executor: 'constant-arrival-rate', rate: SOAK_RPS, timeUnit: '1s', duration: SOAK_DURATION, preAllocatedVUs: IS_SMOKE ? 5 : Number(__ENV.PRE_ALLOCATED_VUS || 150), maxVUs: IS_SMOKE ? 15 : Number(__ENV.MAX_VUS || 600) } },
  thresholds: buildThresholds({ read: true, write: true, checkout: true }),
};

export default function () {
  const seed = seedList[0];
  const buyer = pick(seed.buyers, __VU + __ITER);
  const token = buyer?.bearerToken || __ENV.BEARER_TOKEN || null;
  const headers = jsonHeaders({ token });
  const a = pick(seed.multiVendorSkus, __VU + __ITER);
  const b = seed.multiVendorSkus.find((s) => s.storeId !== a?.storeId) || pick(seed.multiVendorSkus, __VU + __ITER + 1);
  if (!a || !b) return;

  for (const item of [a, b]) check(http.post(`${API_ROOT}/ordering/cart/items`, JSON.stringify({ skuId: item.skuId, storeId: item.storeId, quantity: 1 }), { headers, tags: { type: 'write', scenario: 'checkout_soak_4h', endpoint: 'cart_add' } }), { 'soak cart add 200': (x) => x.status === 200 });
  const gov = pick(GOVS, __ITER);
  const payload = JSON.stringify({ paymentMethod: pick(METHODS, __ITER), shippingAddress: { recipientName: buyer?.displayName || 'MENA Soak Buyer', phone: buyer?.phone || '+201001234567', line1: '15 Tahrir Square', city: gov.city, governorateCode: gov.governorateCode, postalCode: '11511', countryCode: 'EG' } });
  const ckHeaders = jsonHeaders({ token, extra: { 'Idempotency-Key': makeIdempotencyKey('k6-soak4h', __VU, __ITER) } });
  const ckRes = http.post(`${API_ROOT}/ordering/checkout`, payload, { headers: ckHeaders, tags: { type: 'checkout', scenario: 'checkout_soak_4h', endpoint: 'checkout_start' } });
  const ckBody = safeJson(ckRes);
  check(ckRes, { 'soak checkout 202': (r) => r.status === 202, 'soak orderGroupId': () => Boolean(ckBody?.orderGroupId) });
  if (!ckBody?.orderGroupId) return;
  if (__ITER % 10 === 0) check(http.post(`${API_ROOT}/ordering/checkout`, payload, { headers: ckHeaders, tags: { type: 'checkout', scenario: 'checkout_soak_4h', endpoint: 'checkout_replay' } }), { 'soak replay 202': (r) => r.status === 202, 'soak replay same group': (r) => safeJson(r)?.orderGroupId === ckBody.orderGroupId });
  check(http.get(`${API_ROOT}/ordering/checkout/${ckBody.orderGroupId}`, { headers: jsonHeaders({ token, csrf: false }), tags: { type: 'read', scenario: 'checkout_soak_4h', endpoint: 'checkout_status' } }), { 'soak status 200': (r) => r.status === 200 });
}
