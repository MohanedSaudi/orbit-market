import http from 'k6/http';
import { check } from 'k6';
import { SharedArray } from 'k6/data';
import { Rate } from 'k6/metrics';
import { API_ROOT, IS_SMOKE, buildThresholds, parseSeedJson, pick, safeJson } from '../lib/config.js';

const seedList = new SharedArray('orbit-peak-burst-seed', () => parseSeedJson(open(__ENV.SEED_FILE || './seed-peak.sample.json')));
const CDN_ROOT = __ENV.CDN_URL ? `${__ENV.CDN_URL.replace(/\/+$/, '')}${__ENV.API_PREFIX || '/api/v1'}` : API_ROOT;
const SUSTAINED_RPS = IS_SMOKE ? 10 : Number(__ENV.SUSTAINED_RPS || 5000);
const PEAK_RPS = IS_SMOKE ? 20 : Number(__ENV.PEAK_RPS || 20000);
const REQUIRE_CDN_HIT = (__ENV.REQUIRE_CDN_HIT || 'false').toLowerCase() === 'true';
const cacheHitRate = new Rate('cdn_or_redis_cache_hit');
const MENA_HEADERS = { 'Accept-Language': 'ar-EG,en;q=0.8', 'X-Orbit-Region': 'eg-cairo' };
const STAGES = IS_SMOKE
  ? [{ duration: '5s', target: 10 }, { duration: '10s', target: 20 }]
  : [{ duration: '1m', target: SUSTAINED_RPS }, { duration: '2m', target: PEAK_RPS }, { duration: '3m', target: PEAK_RPS }, { duration: '1m', target: SUSTAINED_RPS }];

export const options = {
  scenarios: { burst_read_20k: { executor: 'ramping-arrival-rate', startRate: SUSTAINED_RPS, timeUnit: '1s', preAllocatedVUs: IS_SMOKE ? 10 : Number(__ENV.PRE_ALLOCATED_VUS || 500), maxVUs: IS_SMOKE ? 30 : Number(__ENV.MAX_VUS || 4000), stages: STAGES } },
  thresholds: { ...buildThresholds({ read: true }), ...(REQUIRE_CDN_HIT ? { cdn_or_redis_cache_hit: ['rate>0.70'] } : {}) },
};

function isEdgeOrRedisHit(headers) {
  const h = Object.fromEntries(Object.entries(headers || {}).map(([k, v]) => [k.toLowerCase(), String(v)]));
  return /hit|revalidated/i.test(`${h['cf-cache-status'] || ''} ${h['x-cache'] || ''} ${h['x-cache-status'] || ''} ${h['x-redis-cache'] || ''}`) || Number(h.age || 0) > 0;
}

export default function () {
  const seed = seedList[0];
  const roll = Math.random();
  const [url, endpoint] = roll < 0.40
    ? [`${CDN_ROOT}/catalog/listings?q=${encodeURIComponent(pick(seed.arabicQueries) || 'هاتف ذكي')}&sortBy=relevance&pageSize=20`, 'burst_search_ar']
    : roll < 0.65
      ? [`${CDN_ROOT}/catalog/listings?q=${encodeURIComponent(pick(seed.englishQueries) || 'smartphone')}&sortBy=price_asc&pageSize=20`, 'burst_search_en']
      : roll < 0.80 ? [`${CDN_ROOT}/catalog/categories/tree`, 'burst_category_tree'] : [`${CDN_ROOT}/catalog/listings/${pick(seed.listingIds)}`, 'burst_pdp'];
  const res = http.get(url, { headers: MENA_HEADERS, tags: { type: 'read', scenario: 'burst_read_20k', endpoint } });
  cacheHitRate.add(isEdgeOrRedisHit(res.headers));
  check(res, { 'burst read 200': (r) => r.status === 200, 'burst read payload': () => Boolean(safeJson(res)) });
}
