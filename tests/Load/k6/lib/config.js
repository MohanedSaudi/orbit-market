export const PROFILE = (__ENV.PROFILE || 'baseline').toLowerCase();
export const IS_SMOKE = PROFILE === 'smoke';
export const BASE_URL = (__ENV.BASE_URL || 'http://localhost:5002').replace(/\/+$/, '');
export const BFF_URL = (__ENV.BFF_URL || 'http://localhost:5000').replace(/\/+$/, '');
export const ORIGIN = (__ENV.ORIGIN || BFF_URL).replace(/\/+$/, '');
export const USE_BFF = (__ENV.USE_BFF || 'false').toLowerCase() === 'true';
export const API_ROOT = USE_BFF ? `${BFF_URL}/bff/api/v1` : `${BASE_URL}${__ENV.API_PREFIX || '/api/v1'}`;

export function buildThresholds({ read = true, write = false, checkout = false } = {}) {
  const thresholds = {
    http_req_failed: ['rate==0'],
  };

  if (read) {
    thresholds['http_req_duration{type:read}'] = ['p(95)<150'];
  }
  if (write) {
    thresholds['http_req_duration{type:write}'] = ['p(95)<400'];
  }
  if (checkout) {
    thresholds['http_req_duration{type:checkout}'] = ['p(95)<2000'];
  }

  return thresholds;
}

export function jsonHeaders({ token = null, csrf = USE_BFF, extra = {} } = {}) {
  const headers = {
    Accept: 'application/json',
    'Content-Type': 'application/json',
    ...extra,
  };

  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }
  if (csrf) {
    headers['X-CSRF'] = '1';
    headers.Origin = ORIGIN;
  }

  return headers;
}

export function csrfHeaders(extra = {}) {
  return {
    'X-CSRF': '1',
    Origin: ORIGIN,
    ...extra,
  };
}

export function makeIdempotencyKey(prefix, vu, iter) {
  const rand = Math.floor(Math.random() * 1e9).toString(36);
  return `${prefix}-${vu}-${iter}-${Date.now().toString(36)}-${rand}`.slice(0, 128);
}

export function pick(items, index = null) {
  if (!Array.isArray(items) || items.length === 0) {
    return null;
  }
  const idx = index === null ? Math.floor(Math.random() * items.length) : Math.abs(index) % items.length;
  return items[idx];
}

export function safeJson(response) {
  try {
    return response.json();
  } catch {
    return null;
  }
}

export function parseSeedJson(rawJson) {
  const parsed = JSON.parse(rawJson);
  return [parsed];
}
