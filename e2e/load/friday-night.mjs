#!/usr/bin/env node
/**
 * Teste de carga "sexta à noite" (F2-QA-01, metas em docs/60-testes-qualidade.md §3), sem dependências:
 *   - Navegação: N usuários simultâneos abrindo cidade, loja e cardápio. Meta: p95 < 300 ms.
 *   - Checkout: pedidos a 20/min sustentados e pico de 60/min (carrinho + cotação + pedido). Meta: p95 < 800 ms, sem o PSP
 *     (pagamento na entrega).
 *
 * Roda contra a API local com o seed de demonstração e o limite por IP desligado (todos os "usuários" saem do mesmo IP):
 *   Identity__MaxOtpPerIpPerHour=100000 RateLimit__PublicPerMinute=1000000 dotnet run --project src/Host/Mawi.Market.Api
 *   node e2e/load/friday-night.mjs
 *
 * Variáveis: API, SLUG, USERS (500), BROWSE_SECONDS (60), CONSUMERS (40), SUSTAINED_PER_MIN (20), SUSTAINED_MINUTES (1),
 * PEAK_PER_MIN (60), PEAK_MINUTES (1), CLEANUP (1 = a loja recusa os pedidos do teste no fim, antes que expirem e pausem a loja).
 * Saída: tabela no terminal e e2e/load/last-report.json. Sai com código 1 se alguma meta falhar.
 */
import { writeFileSync } from 'node:fs';
import { randomUUID } from 'node:crypto';

const env = (name, fallback) => process.env[name] ?? fallback;
const API = env('API', 'http://localhost:5180');
const SLUG = env('SLUG', 'pizzaria-forno-da-praca-11e001');
const SELLER_ID = env('SELLER_ID', '01938c4e-0000-7000-8000-00005e11e001');
const OWNER_EMAIL = env('OWNER_EMAIL', 'marina@demo.mawi.app');
const USERS = Number(env('USERS', 500));
const BROWSE_SECONDS = Number(env('BROWSE_SECONDS', 60));
const CONSUMERS = Number(env('CONSUMERS', 40));
const SUSTAINED_PER_MIN = Number(env('SUSTAINED_PER_MIN', 20));
const SUSTAINED_MINUTES = Number(env('SUSTAINED_MINUTES', 1));
const PEAK_PER_MIN = Number(env('PEAK_PER_MIN', 60));
const PEAK_MINUTES = Number(env('PEAK_MINUTES', 1));
const CLEANUP = env('CLEANUP', '1') === '1';
// Endereço a 1 km da pizzaria de demonstração (o mesmo da Ana no seed).
const HOME = { lat: -22.315, lng: -49.065 };

const samples = new Map(); // nome → { ms: number[], errors: number, statuses: Map }
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function call(name, path, { method = 'GET', body, token, seller, record = true } = {}) {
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
  const ms = performance.now() - started;
  if (record) {
    const s = samples.get(name) ?? { ms: [], errors: 0, statuses: new Map() };
    s.ms.push(ms);
    s.statuses.set(status, (s.statuses.get(status) ?? 0) + 1);
    if (status === 0 || status >= 400) s.errors++;
    samples.set(name, s);
  }
  return { status, json, ms };
}

function percentile(values, p) {
  if (values.length === 0) return 0;
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.min(sorted.length - 1, Math.ceil((p / 100) * sorted.length) - 1)];
}

async function must(name, path, options) {
  const r = await call(name, path, { ...options, record: false });
  if (r.status === 0 || r.status >= 400) throw new Error(`${name}: ${r.status} ${JSON.stringify(r.json)}`);
  return r.json;
}

async function newConsumer() {
  const phone = `1197${Math.floor(1_000_000 + Math.random() * 8_999_999)}`;
  await must('otp', '/api/v1/auth/otp', { method: 'POST', body: { phone } });
  const { code } = await must('dev-otp', `/api/v1/dev/otp?phone=${phone}`);
  const tokens = await must('verify', '/api/v1/auth/otp/verify', {
    method: 'POST',
    body: { phone, code, app: 'consumer', deviceId: `load-${phone}`, deviceName: 'Carga', platform: 'web' },
  });
  const address = await must('address', '/api/v1/me/addresses', {
    method: 'POST',
    token: tokens.accessToken,
    body: { label: 'Casa', zipCode: '01001000', street: 'Rua das Acácias', number: '45', district: 'Jardim América', city: 'Cidade Exemplo', state: 'SP', latitude: HOME.lat, longitude: HOME.lng, confirmFarPin: true },
  });
  return { token: tokens.accessToken, addressId: address.id };
}

async function browse(seconds, users) {
  const until = Date.now() + seconds * 1000;
  const pages = [
    ['home: cidades', '/api/v1/public/cities'],
    ['home: cidade do GPS', `/api/v1/public/cities/resolve?lat=${HOME.lat}&lng=${HOME.lng}`],
    ['loja', `/api/v1/public/sellers/${SLUG}`],
    ['cardápio', `/api/v1/public/sellers/${SLUG}/menu`],
  ];
  await Promise.all(
    Array.from({ length: users }, async (_, u) => {
      await sleep(Math.random() * 1000); // chegada espalhada no primeiro segundo
      let i = u;
      while (Date.now() < until) {
        const [name, path] = pages[i++ % pages.length];
        await call(name, path);
        await sleep(500 + Math.random() * 1500); // tempo de leitura entre telas
      }
    }),
  );
}

async function placeOrder(consumer, item, placed) {
  const line = await call('checkout: carrinho', '/api/v1/me/cart/lines', {
    method: 'PUT',
    token: consumer.token,
    body: { itemId: item.id, sizeId: item.sizes[0]?.id ?? null, quantity: 2, secondFlavorId: null, optionIds: [], replaceCart: true },
  });
  if (line.status !== 200) return;
  await call('checkout: cotação', '/api/v1/me/checkout/quote', { method: 'POST', token: consumer.token, body: { addressId: consumer.addressId, paymentMethod: 'cash_on_delivery' } });
  const order = await call('checkout: pedido', '/api/v1/me/orders', {
    method: 'POST',
    token: consumer.token,
    body: { addressId: consumer.addressId, paymentMethod: 'cash_on_delivery', expectedTotalCents: null },
  });
  for (const o of order.json?.orders ?? (order.json?.id ? [order.json] : [])) placed.push(o.id ?? o.orderId);
}

async function orders(consumers, item, perMinute, minutes, placed) {
  const total = Math.round(perMinute * minutes);
  const gap = 60_000 / perMinute;
  const running = [];
  for (let i = 0; i < total; i++) {
    running.push(placeOrder(consumers[i % consumers.length], item, placed));
    await sleep(gap);
  }
  await Promise.all(running);
}

function report(started) {
  const targets = { 'home: cidades': 300, 'home: cidade do GPS': 300, loja: 300, 'cardápio': 300, 'checkout: carrinho': 800, 'checkout: cotação': 800, 'checkout: pedido': 800 };
  const rows = [...samples.entries()].map(([name, s]) => {
    const p95 = percentile(s.ms, 95);
    const target = targets[name];
    const errorRate = s.errors / s.ms.length;
    return {
      name,
      requests: s.ms.length,
      p50: Math.round(percentile(s.ms, 50)),
      p95: Math.round(p95),
      p99: Math.round(percentile(s.ms, 99)),
      max: Math.round(Math.max(...s.ms)),
      errors: s.errors,
      statuses: Object.fromEntries(s.statuses),
      target,
      ok: (target === undefined || p95 < target) && errorRate < 0.01,
    };
  });
  console.log('\nResultado (ms):');
  console.table(rows.map(({ statuses, ...r }) => ({ ...r, ok: r.ok ? 'sim' : 'NÃO' })));
  const result = { api: API, started: new Date(started).toISOString(), users: USERS, browseSeconds: BROWSE_SECONDS, sustainedPerMin: SUSTAINED_PER_MIN, peakPerMin: PEAK_PER_MIN, rows };
  writeFileSync(new URL('./last-report.json', import.meta.url), JSON.stringify(result, null, 2));
  return rows.every((r) => r.ok);
}

async function main() {
  const started = Date.now();
  const menu = await must('menu', `/api/v1/public/sellers/${SLUG}/menu`);
  if (menu.status.state !== 'open') throw new Error(`A loja ${SLUG} está "${menu.status.state}": abra-a (Portal → Horário) antes do teste.`);
  const item = menu.sections.flatMap((s) => s.items).find((i) => i.available && i.optionGroups.every((g) => g.min === 0));
  if (!item) throw new Error('Nenhum item simples disponível no cardápio para o checkout.');

  console.log(`Preparando ${CONSUMERS} consumidores…`);
  const consumers = [];
  for (let i = 0; i < CONSUMERS; i += 10) consumers.push(...(await Promise.all(Array.from({ length: Math.min(10, CONSUMERS - i) }, newConsumer))));

  const placed = [];
  console.log(`Navegação: ${USERS} usuários por ${BROWSE_SECONDS} s, com pedidos a ${SUSTAINED_PER_MIN}/min por ${SUSTAINED_MINUTES} min e pico de ${PEAK_PER_MIN}/min por ${PEAK_MINUTES} min…`);
  await Promise.all([
    browse(BROWSE_SECONDS, USERS),
    (async () => {
      await orders(consumers, item, SUSTAINED_PER_MIN, SUSTAINED_MINUTES, placed);
      await orders(consumers, item, PEAK_PER_MIN, PEAK_MINUTES, placed);
    })(),
  ]);
  console.log(`Pedidos criados: ${placed.length}`);

  if (CLEANUP && placed.length > 0) {
    const { accessToken } = await must('token', `/api/v1/dev/token?email=${OWNER_EMAIL}`, { method: 'POST' });
    let rejected = 0;
    for (const id of placed) {
      const r = await call('limpeza', `/api/v1/seller/orders/${id}/reject`, { method: 'POST', token: accessToken, seller: SELLER_ID, body: { reason: 'Teste de carga' }, record: false });
      if (r.status === 200) rejected++;
    }
    console.log(`Pedidos do teste recusados pela loja: ${rejected} de ${placed.length}.`);
  }

  process.exit(report(started) ? 0 : 1);
}

main().catch((e) => {
  console.error(e.message);
  process.exit(2);
});
