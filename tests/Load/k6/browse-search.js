import http from 'k6/http';
import { check } from 'k6';
import { SharedArray } from 'k6/data';
import {
  API_ROOT,
  IS_SMOKE,
  buildThresholds,
  parseSeedJson,
  pick,
  safeJson,
} from './lib/config.js';

const seedList = new SharedArray('orbit-browse-seed', () =>
  parseSeedJson(open(__ENV.SEED_FILE || './seed-data.sample.json')),
);

const TARGET_RPS = IS_SMOKE ? 10 : Number(__ENV.TARGET_RPS || 1500);
const DURATION = IS_SMOKE ? '15s' : (__ENV.DURATION || '5m');
const PRE_ALLOCATED_VUS = IS_SMOKE ? 10 : Number(__ENV.PRE_ALLOCATED_VUS || 300);
const MAX_VUS = IS_SMOKE ? 30 : Number(__ENV.MAX_VUS || 1500);

const SORTS = ['relevance', 'newest', 'price_asc', 'price_desc', 'rating_desc'];

export const options = {
  scenarios: {
    browse_search: {
      executor: 'constant-arrival-rate',
      rate: TARGET_RPS,
      timeUnit: '1s',
      duration: DURATION,
      preAllocatedVUs: PRE_ALLOCATED_VUS,
      maxVUs: MAX_VUS,
    },
  },
  thresholds: buildThresholds({ read: true }),
};

export function setup() {
  const seed = seedList[0];
  const res = http.get(`${API_ROOT}/catalog/listings?sortBy=newest&pageSize=20`, {
    tags: { type: 'read', scenario: 'browse_search', endpoint: 'setup_listings' },
  });
  const body = safeJson(res);
  const discoveredListings = Array.isArray(body?.items)
    ? body.items.map((x) => x.productId).filter(Boolean)
    : [];
  const discoveredCategories = Array.isArray(body?.items)
    ? [...new Set(body.items.map((x) => x.categoryId).filter(Boolean))]
    : [];

  return {
    listingIds: discoveredListings.length > 0 ? discoveredListings : seed.listingIds,
    categoryIds: discoveredCategories.length > 0 ? discoveredCategories : seed.categoryIds,
    arabicQueries: seed.arabicQueries,
    englishQueries: seed.englishQueries,
    brands: seed.brands,
  };
}

export default function (data) {
  const roll = Math.random();

  if (roll < 0.35) {
    const q = pick(data.arabicQueries) || 'هاتف ذكي';
    const url = `${API_ROOT}/catalog/listings?q=${encodeURIComponent(q)}&sortBy=relevance&pageSize=20`;
    const res = http.get(url, {
      tags: { type: 'read', scenario: 'browse_search', endpoint: 'search_ar' },
    });
    const body = safeJson(res);
    check(res, {
      'search_ar status is 200': (r) => r.status === 200,
      'search_ar returns items array': () => Array.isArray(body?.items),
    });
    return;
  }

  if (roll < 0.60) {
    const q = pick(data.englishQueries) || 'smartphone';
    const sortBy = pick(SORTS) || 'price_asc';
    const brand = Math.random() < 0.3 ? pick(data.brands) : null;
    let url = `${API_ROOT}/catalog/listings?q=${encodeURIComponent(q)}&minPriceMinor=5000&maxPriceMinor=500000&sortBy=${sortBy}&pageSize=20`;
    if (brand) {
      url += `&brand=${encodeURIComponent(brand)}`;
    }
    const res = http.get(url, {
      tags: { type: 'read', scenario: 'browse_search', endpoint: 'search_en_faceted' },
    });
    const body = safeJson(res);
    check(res, {
      'search_en status is 200': (r) => r.status === 200,
      'search_en returns items array': () => Array.isArray(body?.items),
    });
    return;
  }

  if (roll < 0.80) {
    if (roll < 0.68) {
      const treeRes = http.get(`${API_ROOT}/catalog/categories/tree`, {
        tags: { type: 'read', scenario: 'browse_search', endpoint: 'category_tree' },
      });
      check(treeRes, {
        'category_tree status is 200': (r) => r.status === 200,
      });
      return;
    }

    const catId = pick(data.categoryIds);
    const base = catId
      ? `${API_ROOT}/catalog/listings?categoryId=${catId}&sortBy=newest&pageSize=20`
      : `${API_ROOT}/catalog/listings?sortBy=newest&pageSize=20`;
    const page1 = http.get(base, {
      tags: { type: 'read', scenario: 'browse_search', endpoint: 'browse_category_p1' },
    });
    const body1 = safeJson(page1);
    check(page1, {
      'browse p1 status is 200': (r) => r.status === 200,
      'browse p1 returns items': () => Array.isArray(body1?.items),
    });

    if (body1?.hasMore && body1?.nextCursor) {
      const page2 = http.get(`${base}&cursor=${encodeURIComponent(body1.nextCursor)}`, {
        tags: { type: 'read', scenario: 'browse_search', endpoint: 'browse_category_p2' },
      });
      check(page2, {
        'browse p2 status is 200': (r) => r.status === 200,
      });
    }
    return;
  }

  const listingId = pick(data.listingIds);
  if (!listingId) {
    return;
  }
  const pdpRes = http.get(`${API_ROOT}/catalog/listings/${listingId}`, {
    tags: { type: 'read', scenario: 'browse_search', endpoint: 'listing_details' },
  });
  const pdpBody = safeJson(pdpRes);
  check(pdpRes, {
    'pdp status is 200': (r) => r.status === 200,
    'pdp returns listing': () => Boolean(pdpBody?.listing?.listingId),
  });
}
