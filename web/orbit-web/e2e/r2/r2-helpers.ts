import { Page } from '@playwright/test';
import {
  assertNoCriticalOrSeriousA11yViolations,
  Credentials,
  getCredentials,
  LocaleCode,
  setLocaleAndAssertDirection,
  signInViaKeycloakIfConfigured,
  UserRoleKey,
} from '../src/fixtures/e2e-helpers';

declare const process: { readonly env: Record<string, string | undefined> };
const T = '2026-12-26T12:00:00Z';
const F = '2099-12-31T23:59:59Z';
const ROLES: Record<UserRoleKey, string> = {
  BUYER: '["Buyer"]',
  VENDOR: '["VendorOwner"]',
  ADMIN: '["Admin","Finance","Support"]',
};
export const id = (n: number) => `01950000-0000-7000-8000-00000000000${n}`;
export interface R2Session {
  readonly live: boolean;
  readonly adClicks: string[];
  officer: string;
  reviewedBy: string | null;
}
export const approverCreds = (): Credentials | null => {
  const e = process.env['E2E_FINANCE_APPROVER_EMAIL'];
  const p = process.env['E2E_FINANCE_APPROVER_PASSWORD'];
  return e && p ? { email: e, password: p } : null;
};
const ret = (st: string) =>
  `{"returnRequestId":"${id(5)}","subOrderId":"${id(3)}","orderGroupId":"${id(1)}","buyerId":"${id(8)}","storeId":"${id(1)}","status":"${st}","reason":"Defective","details":"Broken","photoUrls":["https://cdn.orbit.test/p.jpg"],"maxRefundableMinorUnits":50000,"currencyCode":"EGP","requestedAt":"${T}"}`;
const GET_STUBS: Record<string, string> = {
  '/catalog/listings': `{"items":[{"productId":"${id(2)}","storeId":"${id(1)}","storeName":"Cairo Tech","storeNameAr":"كايرو تك","categoryId":"${id(1)}","title":{"ar":"سماعة","en":"Headset"},"slug":"headset","brand":"Orbit","minPriceMinor":50000,"currency":"EGP","ratingAverage":4.8,"ratingCount":5,"primaryImageStorageKey":null,"publishedAt":"${T}"}],"nextCursor":null,"hasMore":false,"appliedSort":"relevance"}`,
  '/ads/placements': `[{"bookingId":"bk-1","slotId":"slot-1","storeId":"${id(1)}","startsAt":"${T}","endsAt":"${F}","totalFeeMinorUnits":10000,"currencyCode":"EGP","creativeUrl":"data:image/svg+xml;utf8,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20width='600'%20height='120'/%3E","status":"Active"}]`,
  '/ads/sponsored-slots': `[{"campaignId":"cmp-1","storeId":"${id(1)}","productId":"${id(2)}","slotPosition":1,"clickToken":"tok-r2-valid","tokenExpiresAt":"${F}"}]`,
  '/ordering/cart': `{"cartId":"cart-r2","isGuest":false,"status":"Active","expiresAt":"${F}","pricedAt":"${T}","currencyCode":"EGP","subtotalMinorUnits":50000,"items":[{"cartItemId":"ci-1","skuId":"sku-1","storeId":"${id(1)}","skuCode":"SKU-1","quantity":1,"unitPriceMinorUnits":50000,"lineTotalMinorUnits":50000,"taxRate":0.14,"currencyCode":"EGP","isPriceAvailable":true}]}`,
  '/ordering/orders': `{"buyerId":"${id(8)}","orders":[{"subOrderId":"${id(3)}","orderGroupId":"${id(1)}","storeId":"${id(1)}","status":"Delivered","subtotalMinorUnits":50000,"shippingFeeMinorUnits":5000,"totalMinorUnits":55000,"currencyCode":"EGP","activeLineCount":1,"totalItemQuantity":1,"placedAt":"${T}","deliveredAt":"${T}"}]}`,
  '/timeline': `{"subOrderId":"${id(3)}","orderGroupId":"${id(1)}","buyerId":"${id(8)}","storeId":"${id(1)}","currentStatus":"Delivered","returnWindowClosesAt":"${F}","entries":[{"milestone":"Delivered","occurredAt":"${T}","details":null}]}`,
  '/rating-summary': `{"productId":"${id(2)}","averageRating":5,"reviewCount":1,"oneStarCount":0,"twoStarCount":0,"threeStarCount":0,"fourStarCount":0,"fiveStarCount":1}`,
  '/reviews/products/': `{"productId":"${id(2)}","page":1,"pageSize":20,"totalCount":0,"items":[]}`,
  '/reviews/pending': `{"page":1,"pageSize":20,"totalCount":1,"items":[{"reviewId":"${id(6)}","productId":"${id(2)}","authorDisplayName":"Mona","rating":5,"title":"Great","body":"Works well","createdAtUtc":"${T}"}]}`,
  '/moderate': `{"reviewId":"${id(6)}","status":"Approved","moderatedAtUtc":"${T}"}`,
  '/wallet': `{"wallet":{"walletId":"w-1","storeId":"${id(1)}","balanceMinorUnits":250000,"lowBalanceThresholdMinorUnits":20000,"currencyCode":"EGP","updatedAt":"${T}"},"entries":[]}`,
  '/categories/tree': '{"categories":[]}',
  '/shipments': `{"storeId":"${id(1)}","shipments":[]}`,
  '/damaged-stock': `{"storeId":"${id(1)}","items":[]}`,
};

export async function initR2(
  page: Page,
  url: string,
  role: UserRoleKey,
  override?: Credentials | null,
): Promise<R2Session> {
  const s: R2Session = {
    live: false,
    adClicks: [],
    officer: 'officer-1',
    reviewedBy: null,
  };
  const creds = override !== undefined ? override : getCredentials(role);
  if (creds) {
    await signInViaKeycloakIfConfigured(page, url, creds);
    return { ...s, live: true };
  }
  let [imp, bSt] = [false, 'Built'];
  await page.route('**/bff/**', async (r) => {
    const p = new URL(r.request().url()).pathname;
    const post = r.request().method() === 'POST';
    const send = (body: string, status = 200) =>
      r.fulfill({ status, contentType: 'application/json', body });
    if (p.endsWith('/bff/user'))
      return send(
        `{"sub":"${s.officer}","email":"${s.officer}@orbit.test","name":"${s.officer}","sid":"sid-r2","acr":"2","authTime":"${T}","roles":${ROLES[role]},"isImpersonating":${imp},"actorId":${imp ? `"${s.officer}"` : 'null'},"subjectId":${imp ? `"${id(8)}"` : 'null'},"impersonationId":${imp ? '"imp-r2"' : 'null'},"impersonationExpiresAt":${imp ? `"${F}"` : 'null'}}`,
      );
    if (p.endsWith('/impersonation/start')) {
      imp = true;
      return send(
        `{"impersonationId":"imp-r2","actorId":"${s.officer}","subjectUserId":"${id(8)}","subjectId":"${id(8)}","subjectEmail":"buyer@orbit.test","subjectDisplayName":"Mona","startedAt":"${T}","expiresAt":"${F}"}`,
      );
    }
    if (p.endsWith('/impersonation/stop')) {
      imp = false;
      return r.fulfill({ status: 204 });
    }
    if (p.endsWith('/ads/clicks') && post) {
      const tok = (r.request().postDataJSON() as { clickToken?: string } | null)
        ?.clickToken;
      if (tok) s.adClicks.push(tok);
      return send('{"accepted":true,"charged":true}');
    }
    if (p.endsWith('/returns') && post) return send(ret('Requested'), 201);
    if (p.includes('/stores/') && p.endsWith('/returns'))
      return send(`{"storeId":"${id(1)}","returns":[${ret('Requested')}]}`);
    if (p.includes('/returns/') && p.endsWith('/approve'))
      return send(ret('Approved'));
    if (p.endsWith('/reviews') && post)
      return send(
        `{"reviewId":"${id(6)}","orderLineId":"${id(4)}","productId":"${id(2)}","status":"Pending","createdAtUtc":"${T}"}`,
        201,
      );
    if (p.includes('/payout-batches')) {
      if (p.endsWith('/review')) {
        bSt = 'Reviewed';
        s.reviewedBy = s.officer;
      }
      const app = p.endsWith('/approve');
      if (app) bSt = 'Completed';
      const batch = `{"id":"${id(7)}","idempotencyKey":"idem-1","currencyCode":"EGP","totalAmountMinorUnits":100000,"status":"${bSt}","builtBy":"system","builtAt":"${T}","reviewedBy":${s.reviewedBy ? `"${s.reviewedBy}"` : 'null'},"reviewedAt":${s.reviewedBy ? `"${T}"` : 'null'},"approvedBy":${bSt === 'Completed' ? `"${s.officer}"` : 'null'},"lines":[{"id":"pl-1","vendorId":"${id(1)}","bankAccountId":"ba-1","maskedIban":"EG**1234","amountMinorUnits":100000,"currencyCode":"EGP","lineIdempotencyKey":"li-1","status":"Pending"}]}`;
      return send(
        app
          ? `{"batch":${batch},"sentCount":1,"failedCount":0,"alreadyProcessed":false}`
          : p.endsWith('/payout-batches')
            ? `[${batch}]`
            : batch,
      );
    }
    const key = Object.keys(GET_STUBS).find((k) => p.includes(k));
    return send(key ? GET_STUBS[key] : '[]');
  });
  return s;
}

export async function openR2(
  page: Page,
  base: string,
  path: string,
  role: UserRoleKey,
  loc: LocaleCode,
) {
  const s = await initR2(page, base, role);
  await page.goto(`${base}${path}`);
  await setLocaleAndAssertDirection(page, loc);
  return s;
}

export const checkA11y = async (p: Page, loc: LocaleCode, tag: string) => {
  await setLocaleAndAssertDirection(p, loc);
  await assertNoCriticalOrSeriousA11yViolations(p, tag);
};
