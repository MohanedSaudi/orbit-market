import http from 'k6/http';
import { check } from 'k6';
import { SharedArray } from 'k6/data';
import {
  API_ROOT,
  BFF_URL,
  IS_SMOKE,
  buildThresholds,
  csrfHeaders,
  jsonHeaders,
  parseSeedJson,
  pick,
  safeJson,
} from './lib/config.js';

const seedList = new SharedArray('orbit-login-seed', () =>
  parseSeedJson(open(__ENV.SEED_FILE || './seed-data.sample.json')),
);

const AUTH_MODE = (__ENV.AUTH_MODE || 'bff').toLowerCase();
const PEAK_RPS = IS_SMOKE ? 2 : Number(__ENV.LOGIN_PEAK_RPS || 100);
const PRE_ALLOCATED_VUS = IS_SMOKE ? 5 : Number(__ENV.PRE_ALLOCATED_VUS || 150);
const MAX_VUS = IS_SMOKE ? 15 : Number(__ENV.MAX_VUS || 600);

export const options = {
  scenarios: {
    login_storm: {
      executor: 'ramping-arrival-rate',
      startRate: IS_SMOKE ? 1 : Math.max(10, Math.floor(PEAK_RPS / 5)),
      timeUnit: '1s',
      preAllocatedVUs: PRE_ALLOCATED_VUS,
      maxVUs: MAX_VUS,
      stages: IS_SMOKE
        ? [{ target: PEAK_RPS, duration: '15s' }]
        : [
            { target: Math.ceil(PEAK_RPS / 2), duration: '30s' },
            { target: PEAK_RPS, duration: '90s' },
            { target: PEAK_RPS, duration: '60s' },
            { target: 0, duration: '30s' },
          ],
    },
  },
  thresholds: buildThresholds({ read: true, write: true }),
};

function extractKeycloakFormAction(html) {
  const match = html && html.match(/id=["']kc-form-login["'][^>]*action=["']([^"']+)["']/i)
    || html && html.match(/<form[^>]*action=["']([^"']+)["']/i);
  if (!match || !match[1]) {
    return null;
  }
  return match[1].replace(/&amp;/g, '&');
}

function runBffLoginStorm(buyer) {
  const jar = http.cookieJar();
  jar.clear(BFF_URL);

  const challengeRes = http.get(`${BFF_URL}/bff/login?returnUrl=/`, {
    tags: { type: 'read', scenario: 'login_storm', endpoint: 'bff_login_challenge' },
  });
  const formAction = extractKeycloakFormAction(challengeRes.body);
  check(challengeRes, {
    'bff login reached keycloak form': (r) => r.status === 200 && Boolean(formAction),
  });
  if (!formAction) {
    return;
  }

  const authRes = http.post(
    formAction,
    { username: buyer.email, password: buyer.password },
    {
      headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
      tags: { type: 'write', scenario: 'login_storm', endpoint: 'oidc_authenticate' },
    },
  );
  check(authRes, {
    'oidc login callback succeeded': (r) => r.status >= 200 && r.status < 400,
  });

  const userRes = http.get(`${BFF_URL}/bff/user`, {
    tags: { type: 'read', scenario: 'login_storm', endpoint: 'bff_user' },
  });
  const userBody = safeJson(userRes);
  check(userRes, {
    'bff user is 200 with sub': (r) => r.status === 200 && Boolean(userBody?.sub),
  });

  const profileRes = http.get(`${BFF_URL}/bff/api/v1/identity/profiles/me`, {
    tags: { type: 'read', scenario: 'login_storm', endpoint: 'identity_profile' },
  });
  check(profileRes, {
    'profile me is 200': (r) => r.status === 200,
  });

  const sessionsRes = http.get(`${BFF_URL}/bff/api/v1/identity/sessions`, {
    tags: { type: 'read', scenario: 'login_storm', endpoint: 'identity_sessions' },
  });
  check(sessionsRes, {
    'sessions list is 200': (r) => r.status === 200,
  });

  const logoutRes = http.post(`${BFF_URL}/bff/logout`, null, {
    headers: csrfHeaders(),
    tags: { type: 'write', scenario: 'login_storm', endpoint: 'bff_logout' },
  });
  check(logoutRes, {
    'bff logout is 204': (r) => r.status === 204,
  });
}

function runTokenValidationStorm(buyer) {
  const token = buyer?.bearerToken || __ENV.BEARER_TOKEN || '';
  const headers = jsonHeaders({ token, csrf: false });

  const profileRes = http.get(`${API_ROOT}/identity/profiles/me`, {
    headers,
    tags: { type: 'read', scenario: 'login_storm', endpoint: 'identity_profile' },
  });
  check(profileRes, {
    'token profile me is 200': (r) => r.status === 200,
  });

  const sessionsRes = http.get(`${API_ROOT}/identity/sessions`, {
    headers,
    tags: { type: 'read', scenario: 'login_storm', endpoint: 'identity_sessions' },
  });
  check(sessionsRes, {
    'token sessions list is 200': (r) => r.status === 200,
  });
}

export default function () {
  const seed = seedList[0];
  const buyer = pick(seed.buyers, __VU + __ITER);

  if (AUTH_MODE === 'token') {
    runTokenValidationStorm(buyer);
    return;
  }

  runBffLoginStorm(buyer);
}
