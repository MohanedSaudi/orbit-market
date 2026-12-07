import http from 'k6/http';
import { check } from 'k6';
import { SharedArray } from 'k6/data';
import {
  API_ROOT,
  IS_SMOKE,
  buildThresholds,
  jsonHeaders,
  makeIdempotencyKey,
  parseSeedJson,
  pick,
  safeJson,
} from './lib/config.js';

const seedList = new SharedArray('orbit-checkout-seed', () =>
  parseSeedJson(open(__ENV.SEED_FILE || './seed-data.sample.json')),
);

const SOAK_RPS = IS_SMOKE ? 1 : Number(__ENV.SOAK_RPS || 25);
const SOAK_DURATION = IS_SMOKE ? '15s' : (__ENV.SOAK_DURATION || '30m');
const PRE_ALLOCATED_VUS = IS_SMOKE ? 5 : Number(__ENV.PRE_ALLOCATED_VUS || 100);
const MAX_VUS = IS_SMOKE ? 15 : Number(__ENV.MAX_VUS || 400);

const PAYMENT_METHODS = ['Card', 'Meeza', 'MobileWallet'];
const GOVERNORATES = [
  { city: 'Cairo', governorateCode: 'CAI' },
  { city: 'Giza', governorateCode: 'GIZ' },
  { city: 'Alexandria', governorateCode: 'ALX' },
];

export const options = {
  scenarios: {
    checkout_soak: {
      executor: 'constant-arrival-rate',
      rate: SOAK_RPS,
      timeUnit: '1s',
      duration: SOAK_DURATION,
      preAllocatedVUs: PRE_ALLOCATED_VUS,
      maxVUs: MAX_VUS,
    },
  },
  thresholds: buildThresholds({ read: true, write: true, checkout: true }),
};

function selectTwoDistinctVendorSkus(skus, offset) {
  const first = pick(skus, offset);
  const second = skus.find((s, i) => i !== offset % skus.length && s.storeId !== first?.storeId)
    || pick(skus, offset + 1);
  return [first, second];
}

export default function () {
  const seed = seedList[0];
  const buyer = pick(seed.buyers, __VU + __ITER);
  const token = buyer?.bearerToken || __ENV.BEARER_TOKEN || null;
  const headers = jsonHeaders({ token });

  const [itemA, itemB] = selectTwoDistinctVendorSkus(seed.multiVendorSkus, __VU + __ITER);
  if (!itemA || !itemB) {
    return;
  }

  const addARes = http.post(
    `${API_ROOT}/ordering/cart/items`,
    JSON.stringify({ skuId: itemA.skuId, storeId: itemA.storeId, quantity: 1 }),
    { headers, tags: { type: 'write', scenario: 'checkout_soak', endpoint: 'cart_add_vendor_a' } },
  );
  check(addARes, { 'add vendor A item is 200': (r) => r.status === 200 });

  const addBRes = http.post(
    `${API_ROOT}/ordering/cart/items`,
    JSON.stringify({ skuId: itemB.skuId, storeId: itemB.storeId, quantity: 1 }),
    { headers, tags: { type: 'write', scenario: 'checkout_soak', endpoint: 'cart_add_vendor_b' } },
  );
  check(addBRes, { 'add vendor B item is 200': (r) => r.status === 200 });

  const cartRes = http.get(`${API_ROOT}/ordering/cart`, {
    headers: jsonHeaders({ token, csrf: false }),
    tags: { type: 'read', scenario: 'checkout_soak', endpoint: 'cart_get' },
  });
  const cartBody = safeJson(cartRes);
  check(cartRes, {
    'get cart is 200': (r) => r.status === 200,
    'cart contains multi-vendor lines': () => Array.isArray(cartBody?.items) && cartBody.items.length >= 2,
  });

  const gov = pick(GOVERNORATES, __ITER);
  const paymentMethod = pick(PAYMENT_METHODS, __ITER);
  const idempotencyKey = makeIdempotencyKey('k6-soak', __VU, __ITER);
  const checkoutPayload = JSON.stringify({
    paymentMethod,
    shippingAddress: {
      recipientName: buyer?.displayName || 'MENA Load Buyer',
      phone: buyer?.phone || '+201001234567',
      line1: '15 Tahrir Square',
      line2: 'Floor 3',
      city: gov.city,
      governorateCode: gov.governorateCode,
      postalCode: '11511',
      countryCode: 'EG',
    },
  });
  const checkoutHeaders = jsonHeaders({
    token,
    extra: { 'Idempotency-Key': idempotencyKey },
  });

  const checkoutRes = http.post(`${API_ROOT}/ordering/checkout`, checkoutPayload, {
    headers: checkoutHeaders,
    tags: { type: 'checkout', scenario: 'checkout_soak', endpoint: 'checkout_start' },
  });
  const checkoutBody = safeJson(checkoutRes);
  check(checkoutRes, {
    'checkout returns 202 Accepted': (r) => r.status === 202,
    'checkout returns orderGroupId': () => Boolean(checkoutBody?.orderGroupId),
    'checkout returns paymentIntentId': () => Boolean(checkoutBody?.paymentIntentId),
  });

  if (!checkoutBody?.orderGroupId) {
    return;
  }

  if (__ITER % 10 === 0) {
    const replayRes = http.post(`${API_ROOT}/ordering/checkout`, checkoutPayload, {
      headers: checkoutHeaders,
      tags: { type: 'checkout', scenario: 'checkout_soak', endpoint: 'checkout_idempotent_replay' },
    });
    const replayBody = safeJson(replayRes);
    check(replayRes, {
      'idempotent replay returns 202': (r) => r.status === 202,
      'idempotent replay preserves orderGroupId': () => replayBody?.orderGroupId === checkoutBody.orderGroupId,
    });
  }

  const statusRes = http.get(`${API_ROOT}/ordering/checkout/${checkoutBody.orderGroupId}`, {
    headers: jsonHeaders({ token, csrf: false }),
    tags: { type: 'read', scenario: 'checkout_soak', endpoint: 'checkout_status' },
  });
  const statusBody = safeJson(statusRes);
  check(statusRes, {
    'checkout status is 200': (r) => r.status === 200,
    'checkout status matches orderGroupId': () => statusBody?.orderGroupId === checkoutBody.orderGroupId,
  });
}
