#!/usr/bin/env node
/**
 * Teste de carga da busca do Desapega (F4-QA-01 / SPEC-CLS-002 / docs/60 §3):
 *   - 500 usuários simultâneos consultando /api/v1/public/search/listings (typo, atributos,
 *     faixa de preço, raio geográfico, ordenações) e /api/v1/public/ads/showcase.
 *   - Meta: p95 < 300 ms, 0 erros.
 *
 * Uso (com a API rodando com RateLimit__PublicPerMinute=1000000):
 *   node e2e/load/classifieds-search-load.mjs
 */

const env = (name, fallback) => process.env[name] ?? fallback;
const API = env('API', 'http://127.0.0.1:5180');
const USERS = Number(env('USERS', 500));
const DURATION_SECONDS = Number(env('DURATION_SECONDS', 15));
const TARGET_P95_MS = Number(env('TARGET_P95_MS', 300));

const hotQueries = [
  '/api/v1/public/search/listings?q=notebuk',
  '/api/v1/public/search/listings?q=bicicleta&sort=price_asc',
  '/api/v1/public/search/listings?attr=marca:Lenovo',
  '/api/v1/public/search/listings?city=Cidade%20Exemplo&condition=like_new',
  '/api/v1/public/search/listings?lat=-22.32&lng=-49.07&radiusKm=10&sort=nearest',
  '/api/v1/public/search/listings?sort=recent',
  '/api/v1/public/ads/showcase?city=Cidade%20Exemplo',
];

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const latencies = [];
const statuses = new Map();
let errors = 0;

async function hit(path) {
  const started = performance.now();
  let status = 0;
  try {
    const resp = await fetch(`${API}${path}`, { headers: { Accept: 'application/json' } });
    status = resp.status;
    await resp.text();
    const ms = performance.now() - started;
    latencies.push(ms);
    if (status !== 200) errors++;
  } catch {
    errors++;
  }
  statuses.set(status, (statuses.get(status) ?? 0) + 1);
}

async function main() {
  for (let i = 0; i < hotQueries.length; i++) {
    await hit(hotQueries[i]);
  }
  latencies.length = 0;
  statuses.clear();
  errors = 0;

  const startedAt = performance.now();
  const until = Date.now() + DURATION_SECONDS * 1000;

  await Promise.all(
    Array.from({ length: USERS }, async (_, u) => {
      await sleep(Math.random() * 1000);
      let step = u;
      while (Date.now() < until) {
        const path =
          step % 20 === 0
            ? `/api/v1/public/search/listings?q=notebuk&maxPriceCents=${250000 + ((step * 31) % 50000)}`
            : hotQueries[step % hotQueries.length];
        step++;
        await hit(path);
        await sleep(500 + Math.random() * 1500);
      }
    }),
  );

  const elapsedMs = performance.now() - startedAt;
  latencies.sort((a, b) => a - b);
  const p50 = latencies[Math.floor(latencies.length * 0.5)] ?? 0;
  const p95 = latencies[Math.floor(latencies.length * 0.95)] ?? 0;
  const p99 = latencies[Math.floor(latencies.length * 0.99)] ?? 0;
  const avg = latencies.reduce((acc, v) => acc + v, 0) / Math.max(1, latencies.length);

  const report = {
    suite: 'classifieds-search-load',
    users: USERS,
    durationSeconds: DURATION_SECONDS,
    totalRequests: latencies.length + errors,
    errors,
    statuses: Object.fromEntries(statuses),
    elapsedMs: Math.round(elapsedMs),
    avgMs: Number(avg.toFixed(1)),
    p50Ms: Number(p50.toFixed(1)),
    p95Ms: Number(p95.toFixed(1)),
    p99Ms: Number(p99.toFixed(1)),
    targetP95Ms: TARGET_P95_MS,
    passed: errors === 0 && p95 < TARGET_P95_MS,
  };

  console.log(JSON.stringify(report, null, 2));
  if (!report.passed) {
    process.exit(1);
  }
}

main();
