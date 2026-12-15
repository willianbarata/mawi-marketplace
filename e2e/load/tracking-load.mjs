#!/usr/bin/env node
/**
 * Teste de carga de rastreio em tempo real (SPEC-RT-001 §7, meta docs/60 §3):
 *   - 300 entregadores simultâneos (cada um na sua entrega ativa) enviando posição a cada 5 s por DURATION_SECONDS.
 *   - Meta: p95 < 300 ms, 0% erros.
 *
 * Pré-requisitos: API rodando com limite por IP/usuário alto (como em friday-night.mjs):
 *   $env:Identity__MaxOtpPerIpPerHour='100000'; $env:RateLimit__PublicPerMinute='1000000'; $env:RateLimit__UserPerMinute='1000000'
 *   dotnet run --project backend/src/Host/Mawi.Market.Api --launch-profile api
 *   node e2e/load/tracking-load.mjs
 */
import { randomUUID } from 'node:crypto';
import { writeFileSync } from 'node:fs';

const env = (name, fallback) => process.env[name] ?? fallback;
const API = env('API', 'http://localhost:5180');
const SLUG = env('SLUG', 'pizzaria-forno-da-praca-11e001');
const SELLER_ID = env('SELLER_ID', '01938c4e-0000-7000-8000-00005e11e001');
const COURIERS = Number(env('COURIERS', 300));
const DURATION_SECONDS = Number(env('DURATION_SECONDS', 20));
const INTERVAL_MS = Number(env('INTERVAL_MS', 5000));
const HOME = { lat: -22.315, lng: -49.065 };

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const samples = [];
const statuses = new Map();
let errors = 0;

async function call(path, { method = 'GET', body, token, seller } = {}) {
  const headers = { Accept: 'application/json' };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (token) headers.Authorization = `Bearer ${token}`;
  if (seller) headers['X-Seller-Id'] = seller;
  if (method === 'POST' || method === 'PATCH') headers['Idempotency-Key'] = randomUUID();
  const started = performance.now();
  let status = 0;
  let json;
  try {
    const response = await fetch(`${API}${path}`, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
    status = response.status;
    const text = await response.text();
    json = text ? JSON.parse(text) : undefined;
  } catch {
    status = 0;
  }
  return { status, json, ms: performance.now() - started };
}

async function must(label, path, options) {
  const r = await call(path, options);
  if (r.status === 0 || r.status >= 400) throw new Error(`${label}: ${r.status} ${JSON.stringify(r.json)}`);
  return r.json;
}

async function login(phone, app) {
  await must('otp', '/api/v1/auth/otp', { method: 'POST', body: { phone } });
  const { code } = await must('dev-otp', `/api/v1/dev/otp?phone=${phone}`);
  return must('verify', '/api/v1/auth/otp/verify', {
    method: 'POST',
    body: { phone, code, app, deviceId: `track-${phone}`, deviceName: 'Carga', platform: 'android' },
  });
}

function percentile(values, p) {
  if (values.length === 0) return 0;
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.min(sorted.length - 1, Math.ceil((p / 100) * sorted.length) - 1)];
}

async function createActiveDelivery(consumer, owner, courier, addressId, item) {
  await must('cart', '/api/v1/me/cart/lines', {
    method: 'PUT',
    token: consumer.accessToken,
    body: { itemId: item.id, sizeId: item.sizes[0]?.id ?? null, quantity: 1, secondFlavorId: null, optionIds: [], replaceCart: true },
  });
  const order = await must('order', '/api/v1/me/orders', {
    method: 'POST',
    token: consumer.accessToken,
    body: { addressId, paymentMethod: 'cash_on_delivery' },
  });
  await must('accept', `/api/v1/seller/orders/${order.id}/accept`, { method: 'POST', body: {}, token: owner.accessToken, seller: SELLER_ID });
  await must('ready', `/api/v1/seller/orders/${order.id}/ready`, { method: 'POST', token: owner.accessToken, seller: SELLER_ID });
  const delivery = await must('assign', `/api/v1/seller/orders/${order.id}/courier`, {
    method: 'POST',
    body: { courierAccountId: courier.accountId },
    token: owner.accessToken,
    seller: SELLER_ID,
  });
  await must('start', `/api/v1/courier/deliveries/${delivery.id}/start`, {
    method: 'POST',
    body: {},
    token: courier.accessToken,
    seller: SELLER_ID,
  });
  return { orderId: order.id, deliveryId: delivery.id };
}

async function main() {
  console.log(`Preparando carga de rastreio: ${COURIERS} entregas ativas enviando posição a cada ${INTERVAL_MS / 1000}s por ${DURATION_SECONDS}s...`);
  const owner = await login('11900000011', 'partner');
  const courier = await login('11900000015', 'courier');
  const consumer = await login('11900000014', 'consumer');
  const addresses = await must('addresses', '/api/v1/me/addresses', { token: consumer.accessToken });
  const addressId = addresses[0].id;
  const menu = await must('menu', `/api/v1/public/sellers/${SLUG}/menu`);
  const item = menu.sections.flatMap((s) => s.items).find((i) => !i.soldOut);

  // Cria uma entrega distinta por entregador virtual (sem disputar a mesma linha no banco).
  const active = [];
  for (let i = 0; i < COURIERS; i++) {
    active.push(await createActiveDelivery(consumer, owner, courier, addressId, item));
  }
  console.log(`${active.length} entregas em andamento. Iniciando envio de posições...`);

  const until = Date.now() + DURATION_SECONDS * 1000;
  try {
    await Promise.all(
      active.map(async (d, idx) => {
        await sleep((idx / active.length) * INTERVAL_MS);
        let step = 0;
        while (Date.now() < until) {
          const lat = HOME.lat + (step % 10) * 0.0001;
          const lng = HOME.lng + (idx % 10) * 0.0001;
          const r = await call(`/api/v1/courier/deliveries/${d.deliveryId}/position`, {
            method: 'POST',
            body: { latitude: lat, longitude: lng },
            token: courier.accessToken,
            seller: SELLER_ID,
          });
          samples.push(r.ms);
          statuses.set(r.status, (statuses.get(r.status) ?? 0) + 1);
          if (r.status !== 200) errors++;
          step++;
          await sleep(INTERVAL_MS);
        }
      }),
    );
  } finally {
    // Limpa todas as entregas de teste em lotes para manter o banco demo limpo.
    for (let i = 0; i < active.length; i += 20) {
      await Promise.all(
        active.slice(i, i + 20).map(async (d) => {
          const detail = await call(`/api/v1/me/orders/${d.orderId}`, { token: consumer.accessToken });
          await call(`/api/v1/courier/deliveries/${d.deliveryId}/confirm`, {
            method: 'POST',
            body: { code: detail.json?.deliveryCode ?? null },
            token: courier.accessToken,
            seller: SELLER_ID,
          });
        }),
      );
    }
  }

  const p50 = Number(percentile(samples, 50).toFixed(1));
  const p95 = Number(percentile(samples, 95).toFixed(1));
  const p99 = Number(percentile(samples, 99).toFixed(1));
  const ok = p95 < 300 && errors === 0;
  const report = {
    couriers: COURIERS,
    durationSeconds: DURATION_SECONDS,
    totalRequests: samples.length,
    errors,
    statuses: Object.fromEntries(statuses),
    p50Ms: p50,
    p95Ms: p95,
    p99Ms: p99,
    ok,
  };
  writeFileSync(new URL('./last-tracking-report.json', import.meta.url), JSON.stringify(report, null, 2));
  console.table([{ ...report, statuses: JSON.stringify(report.statuses) }]);
  if (!ok) process.exit(1);
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
