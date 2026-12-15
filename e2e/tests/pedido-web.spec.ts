import { expect, test } from '@playwright/test';

/**
 * SPEC-WEB-001 (F2-WEB-01):
 * - CA-WEB-02 / CA-WEB-05: SSR HTML de /lojas/[slug] com metatags, Open Graph, canonical, JSON-LD (Restaurant+Menu+BreadcrumbList), CNPJ/razão social e 404 para slug inexistente.
 * - CA-WEB-03: /sitemap.xml listando lojas aprovadas e /robots.txt bloqueando rotas privadas.
 * - CA-WEB-04: pedido completo pela web (desktop e mobile): entrar por celular → escolher item na loja → sacola/checkout → Pix simulado → acompanhamento em tempo real.
 */

const API = 'http://localhost:5180';
const WEB = 'http://localhost:3100';
const SELLER_ID = '01938c4e-0000-7000-8000-00005e11e001';
const SLUG = 'pizzaria-forno-da-praca-11e001';

async function apiLogin(phone: string, app: string): Promise<{ accessToken: string }> {
  await fetch(`${API}/api/v1/auth/otp`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ phone }),
  });
  const { code } = (await (await fetch(`${API}/api/v1/dev/otp?phone=${phone}`)).json()) as { code: string };
  const resp = await fetch(`${API}/api/v1/auth/otp/verify`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ phone, code, app, deviceId: `e2e-web-${phone}`, deviceName: 'E2E', platform: 'web' }),
  });
  return (await resp.json()) as { accessToken: string };
}

test('CA-WEB-02/03/05: SSR, metadados SEO, JSON-LD, 404, sitemap.xml e robots.txt', async ({ request }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Verificação HTTP SSR única');

  // SSR HTML bruto da loja (sem JS) contém título, descrição, canonical, Open Graph, JSON-LD e identificação legal.
  const storeResp = await request.get(`${WEB}/lojas/${SLUG}`);
  expect(storeResp.status()).toBe(200);
  const html = await storeResp.text();

  expect(html).toContain('<html lang="pt-BR"');
  expect(html).toContain('Pizzaria Forno da Praça');
  expect(html).toMatch(/<title>.*Pizzaria Forno da Praça.*<\/title>/);
  expect(html).toMatch(/<meta name="description" content="[^"]*Pizzaria Forno da Praça[^"]*"/);
  expect(html).toMatch(/<meta property="og:title" content="[^"]*Pizzaria Forno da Praça[^"]*"/);
  expect(html).toMatch(/<link rel="canonical" href="[^"]*\/lojas\/pizzaria-forno-da-praca-11e001"/);
  expect(html).toContain('application/ld+json');
  expect(html).toContain('"@type":"Restaurant"');
  expect(html).toContain('"@type":"Menu"');
  expect(html).toContain('"@type":"BreadcrumbList"');
  expect(html).toContain('"priceCurrency":"BRL"');
  expect(html).toContain('CNPJ');

  // Slug inexistente retorna HTTP 404 real.
  const notFoundResp = await request.get(`${WEB}/lojas/loja-que-nao-existe-999999`);
  expect(notFoundResp.status()).toBe(404);

  // /sitemap.xml contém home e a loja aprovada.
  const sitemapResp = await request.get(`${WEB}/sitemap.xml`);
  expect(sitemapResp.status()).toBe(200);
  const sitemap = await sitemapResp.text();
  expect(sitemap).toContain('<urlset');
  expect(sitemap).toContain(`/lojas/${SLUG}`);

  // /robots.txt libera páginas públicas, bloqueia rotas autenticadas e referencia o sitemap.
  const robotsResp = await request.get(`${WEB}/robots.txt`);
  expect(robotsResp.status()).toBe(200);
  const robots = await robotsResp.text();
  expect(robots).toContain('Disallow: /sacola');
  expect(robots).toContain('Disallow: /pedidos');
  expect(robots).toContain('Disallow: /entrar');
  expect(robots).toContain('sitemap.xml');
});

test('CA-WEB-04: pedido completo pela web (desktop e mobile)', async ({ page }) => {
  // Primeira compilação sob demanda de rotas do Next.js em dev pode somar ~60-90 s no primeiro projeto.
  test.setTimeout(180_000);
  // Garante a loja aberta antes do checkout.
  const marina = await apiLogin('11900000011', 'partner');
  await fetch(`${API}/api/v1/seller/resume`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${marina.accessToken}`, 'X-Seller-Id': SELLER_ID, 'Idempotency-Key': crypto.randomUUID() },
    body: '{}',
  });

  // 1) Visitante abre a home SSR e navega até a loja pelo link real.
  await page.goto(WEB);
  await page.evaluate(() => localStorage.clear());
  await page.goto(WEB);
  await expect(page.getByTestId('home-store-card').filter({ hasText: 'Pizzaria Forno da Praça' }).first()).toBeVisible({ timeout: 20_000 });
  await page.getByTestId('home-store-card').filter({ hasText: 'Pizzaria Forno da Praça' }).first().click();

  await expect(page).toHaveURL(new RegExp(`/lojas/${SLUG}`), { timeout: 45_000 });
  await expect(page.getByTestId('store-status')).toContainText('Aberta', { timeout: 20_000 });
  await expect(page.getByTestId('store-legal-info')).toContainText('CNPJ');

  // 2) Ao clicar em Adicionar sem login, direciona para /entrar?next=... e volta à loja após autenticar.
  const calabresa = page.getByTestId('public-menu-item').filter({ hasText: 'Calabresa' }).first();
  await calabresa.getByRole('button', { name: 'Adicionar' }).click();
  await expect(page).toHaveURL(/\/entrar\?next=/, { timeout: 45_000 });

  await page.getByLabel('Celular com DDD').fill('11900000014'); // Ana
  await page.getByRole('button', { name: 'Receber código' }).click();
  const hint = page.getByText(/Ambiente de desenvolvimento — código: \d{6}/);
  await expect(hint).toBeVisible({ timeout: 60_000 });
  const code = (await hint.textContent())!.match(/\d{6}/)![0];
  await page.getByLabel('Código').fill(code);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();

  // Voltou automaticamente para a loja!
  await expect(page).toHaveURL(new RegExp(`/lojas/${SLUG}`), { timeout: 45_000 });

  // 3) Seleciona item, confirma adição à sacola e vai para /sacola.
  const calabresaAfter = page.getByTestId('public-menu-item').filter({ hasText: 'Calabresa' }).first();
  await calabresaAfter.getByRole('button', { name: 'Adicionar' }).click();
  await calabresaAfter.getByTestId('confirm-add').click();
  const replace = page.getByTestId('replace-cart');
  if (await replace.isVisible().catch(() => false)) await replace.click();

  await expect(page.getByTestId('go-to-cart')).toBeVisible({ timeout: 15_000 });
  await page.getByTestId('go-to-cart').click();
  await expect(page).toHaveURL(/\/sacola/, { timeout: 45_000 });
  await expect(page.getByTestId('web-cart-line').first()).toContainText('Calabresa');

  // 4) Finaliza pedido com Pix e paga via simulador dev na página de acompanhamento.
  await page.getByTestId('web-method-pix').click();
  await page.getByTestId('web-place-order').click();
  await expect(page).toHaveURL(/\/pedidos\//, { timeout: 45_000 });
  await expect(page.getByTestId('web-order-status')).toContainText('Aguardando pagamento', { timeout: 15_000 });

  await page.getByTestId('web-start-pix').click();
  await expect(page.getByTestId('web-simulate-pix')).toBeVisible({ timeout: 15_000 });
  await page.getByTestId('web-simulate-pix').click();
  await expect(page.getByTestId('web-order-status')).toContainText('Aguardando aceite', { timeout: 15_000 });
});
