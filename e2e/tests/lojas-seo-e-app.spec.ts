import { expect, test } from '@playwright/test';

/**
 * Etapa 17 (F3-WEB-01 + F3-APP-01):
 * - Site (`apps/web`): loja de varejo exibe "Produtos da loja", página dedicada `/lojas/[slug]/produtos/[prodSlug]`
 *   renderiza em SSR com JSON-LD `Product` + `BreadcrumbList`, e `/sitemap.xml` inclui os produtos publicados.
 * - App MAWI (`apps/mobile` web): aba Lojas (`/stores`) busca produto com erro de digitação (`ventiladr`) e abre o detalhe.
 */

const API = 'http://localhost:5180';
const WEB = 'http://localhost:3100';
const MOBILE = 'http://localhost:8082';

test('Etapa 17 (F3-WEB-01): página SSR de produto com JSON-LD Product e sitemap de produtos', async ({ page, request }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Verificação SSR/sitemap idêntica entre projetos');

  const sellersResp = await request.get(`${API}/api/v1/public/sellers`);
  expect(sellersResp.status()).toBe(200);
  const sellers = (await sellersResp.json()) as Array<{ slug: string; tradeName: string }>;
  const bazar = sellers.find((s) => s.tradeName.includes('Bazar Central'))!;
  expect(bazar).toBeTruthy();

  // 1) Página da loja lista produtos de varejo e link para página dedicada do produto.
  await page.goto(`${WEB}/lojas/${bazar.slug}`);
  await expect(page.getByTestId('store-retail-products')).toBeVisible({ timeout: 20_000 });
  const firstProductBtn = page.getByTestId('view-retail-product').first();
  await expect(firstProductBtn).toBeVisible();
  const productHref = await firstProductBtn.getAttribute('href');
  expect(productHref).toMatch(/^\/lojas\/[^/]+\/produtos\/[^/]+$/);

  await firstProductBtn.click();
  await expect(page).toHaveURL(new RegExp(`${productHref}$`));
  await expect(page.getByTestId('product-detail')).toBeVisible({ timeout: 20_000 });
  await expect(page.getByTestId('product-price')).toBeVisible();
  await expect(page.getByTestId('product-legal-info')).toBeVisible();

  // 2) Verifica JSON-LD Product + BreadcrumbList renderizados no HTML SSR.
  const jsonLdScripts = await page.locator('script[type="application/ld+json"]').allTextContents();
  const parsed = jsonLdScripts.map((txt) => JSON.parse(txt) as Record<string, unknown>);
  const productLd = parsed.find((x) => x['@type'] === 'Product');
  const breadcrumbLd = parsed.find((x) => x['@type'] === 'BreadcrumbList');
  expect(productLd).toBeTruthy();
  expect(productLd?.offers).toBeTruthy();
  expect(breadcrumbLd).toBeTruthy();

  // 3) Verifica sitemap.xml contendo a URL do produto publicado.
  const sitemapResp = await request.get(`${WEB}/sitemap.xml`);
  expect(sitemapResp.status()).toBe(200);
  const sitemapXml = await sitemapResp.text();
  expect(sitemapXml).toContain(productHref!);
});

test('Etapa 17 (F3-APP-01): App MAWI navega para aba Lojas, busca produto e abre detalhe', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Smoke do app mobile web');
  test.setTimeout(120_000);

  await page.goto(MOBILE);
  const openStores = page.getByTestId('open-stores-tab');
  await expect(openStores).toBeVisible({ timeout: 40_000 });
  await openStores.click();

  await expect(page.getByTestId('mobile-search-input')).toBeVisible({ timeout: 20_000 });
  await page.getByTestId('mobile-search-input').fill('ventiladr');
  await page.getByTestId('mobile-search-submit').click();

  const hit = page.getByTestId('mobile-product-hit').filter({ hasText: /Ventilador/i }).first();
  await expect(hit).toBeVisible({ timeout: 20_000 });
  await hit.getByText('Ver produto').click();

  await expect(page.getByTestId('mobile-add-market-cart')).toBeVisible({ timeout: 20_000 });
  await expect(page.getByRole('button', { name: /110V/i })).toBeVisible();
  await expect(page.getByRole('button', { name: /220V/i })).toBeVisible();
});
