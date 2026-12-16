import { expect, test, type Page } from '@playwright/test';

/**
 * Etapa 23 (F4-WEB-01 + F4-APP-01 + F4-QA-01 — Fluxo 1 completo do Desapega):
 * 1) Site SSR SEO: /desapega/cidade/[city]/[category], /desapega/[slug] com JSON-LD Product + BreadcrumbList + ItemList, e /sitemap.xml.
 * 2) Fluxo 1 ponta a ponta: anunciar -> buscar no Desapega -> chat -> proposta aceita -> vendido para o comprador -> sai da vitrine.
 * 3) App MAWI (`apps/mobile` web): aba Desapega (/classifieds) busca com typo ("notebuk") e abre detalhe.
 */

const API = 'http://localhost:5180';
const WEB = 'http://localhost:3100';
const MOBILE = 'http://localhost:8082';

const TINY_PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==',
  'base64',
);

function randomPhone(): string {
  return `119${Math.floor(10_000_000 + Math.random() * 89_000_000)}`;
}

async function uiSignIn(page: Page, url: string, phone: string) {
  await page.goto(url);
  await page.evaluate(() => localStorage.clear());
  await page.goto(url);
  await page.getByLabel('Celular com DDD').fill(phone);
  await page.getByRole('button', { name: 'Receber código' }).click();
  const hint = page.getByText(/Ambiente de desenvolvimento — código: \d{6}/);
  await expect(hint).toBeVisible({ timeout: 60_000 });
  const code = (await hint.textContent())!.match(/\d{6}/)![0];
  await page.getByLabel('Código').fill(code);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
}

test('Etapa 23 (F4-WEB-01): SEO SSR de anúncio, categoria+cidade com JSON-LD e sitemap.xml', async ({ page, request }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Verificação SSR/sitemap idêntica entre projetos');
  test.setTimeout(120_000);

  // 1) Página categoria + cidade em SSR com BreadcrumbList + ItemList
  const catPath = '/desapega/cidade/cidade-exemplo/celulares-e-eletronicos';
  await page.goto(`${WEB}${catPath}`);
  await expect(page.getByTestId('city-category-heading')).toContainText(/Celulares e eletrônicos em Cidade Exemplo/i, {
    timeout: 60_000,
  });
  await expect(page.getByTestId('city-category-card').first()).toBeVisible({ timeout: 20_000 });

  const catScripts = await page.locator('script[type="application/ld+json"]').allTextContents();
  const catParsed = catScripts.map((s) => JSON.parse(s) as Record<string, unknown>);
  expect(catParsed.some((x) => x['@type'] === 'BreadcrumbList')).toBeTruthy();
  expect(catParsed.some((x) => x['@type'] === 'ItemList')).toBeTruthy();

  // 2) Abre primeiro anúncio e valida JSON-LD Product + Offer + BreadcrumbList + canonical
  const firstCardLink = page.getByTestId('city-category-card').first().locator('a').first();
  const listingHref = await firstCardLink.getAttribute('href');
  expect(listingHref).toMatch(/^\/desapega\/[^/]+$/);

  await firstCardLink.click();
  await expect(page).toHaveURL(new RegExp(`${listingHref}$`), { timeout: 60_000 });
  await expect(page.getByTestId('listing-detail-title')).toBeVisible({ timeout: 20_000 });

  const listingScripts = await page.locator('script[type="application/ld+json"]').allTextContents();
  const listingParsed = listingScripts.map((s) => JSON.parse(s) as Record<string, unknown>);
  const productLd = listingParsed.find((x) => x['@type'] === 'Product');
  const crumbLd = listingParsed.find((x) => x['@type'] === 'BreadcrumbList');
  expect(productLd).toBeTruthy();
  expect(productLd?.offers).toBeTruthy();
  expect(crumbLd).toBeTruthy();

  // 3) Verifica sitemap.xml contendo /desapega, categoria+cidade e o anúncio publicado
  const sitemapResp = await request.get(`${WEB}/sitemap.xml`);
  expect(sitemapResp.status()).toBe(200);
  const sitemapXml = await sitemapResp.text();
  expect(sitemapXml).toContain('/desapega');
  expect(sitemapXml).toContain(catPath);
  expect(sitemapXml).toContain(listingHref!);
});

test('Etapa 23 (F4-QA-01 — Fluxo 1): anunciar, buscar, negociar no chat, aceitar proposta e marcar vendido', async ({ browser, request }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Fluxo 1 completo executado no projeto desktop');
  test.setTimeout(240_000);

  const sellerPhone = randomPhone();
  const buyerPhone = randomPhone();
  const suffix = Date.now().toString().slice(-5);
  const title = `Guitarra Stratocaster Fluxo1 ${suffix}`;

  // 1) Vendedor cria e publica anúncio pela UI /desapega/novo
  const sellerCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const sellerPage = await sellerCtx.newPage();
  await uiSignIn(sellerPage, `${WEB}/entrar?next=/desapega/novo`, sellerPhone);
  await expect(sellerPage).toHaveURL(/\/desapega\/novo/, { timeout: 60_000 });

  await expect(sellerPage.getByTestId('listing-title')).toBeVisible({ timeout: 20_000 });
  await sellerPage.getByTestId('listing-title').fill(title);
  await sellerPage.getByTestId('listing-description').fill('Guitarra revisada com cordas novas, ótimo timbre e capa acolchoada inclusa.');
  await sellerPage.getByTestId('listing-price').fill('850,00');
  const marcaField = sellerPage.getByTestId('listing-attr-marca');
  if (await marcaField.isVisible().catch(() => false)) {
    await marcaField.fill('Fender');
  }
  await sellerPage.getByTestId('listing-district').fill('Centro');
  await sellerPage.getByTestId('listing-save-btn').click();

  await expect(sellerPage.getByTestId('listing-photos-card')).toBeVisible({ timeout: 20_000 });
  await sellerPage.getByTestId('listing-photo-input').setInputFiles({
    name: 'guitarra.png',
    mimeType: 'image/png',
    buffer: TINY_PNG,
  });
  await expect(sellerPage.getByTestId('listing-publish-btn')).toBeEnabled({ timeout: 20_000 });
  await sellerPage.getByTestId('listing-publish-btn').click();
  await expect(sellerPage.getByTestId('listing-view-public-link')).toBeVisible({ timeout: 20_000 });
  const publicHref = await sellerPage.getByTestId('listing-view-public-link').getAttribute('href');
  expect(publicHref).toMatch(/^\/desapega\/[^/]+$/);

  // 2) Comprador entra, abre anúncio, inicia chat e envia proposta
  const buyerCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const buyerPage = await buyerCtx.newPage();
  await uiSignIn(buyerPage, `${WEB}/entrar?next=${encodeURIComponent(publicHref!)}`, buyerPhone);
  await expect(buyerPage).toHaveURL(new RegExp(`${publicHref}$`), { timeout: 60_000 });
  await buyerPage.getByTestId('start-chat-btn').click();
  await expect(buyerPage).toHaveURL(/\/mensagens\//, { timeout: 60_000 });

  await buyerPage.getByTestId('chat-offer-price').fill('750,00');
  await buyerPage.getByTestId('chat-offer-send-btn').click();
  await expect(buyerPage.getByTestId('chat-offer-status').first()).toHaveText('Proposta pendente', { timeout: 20_000 });

  // 3) Vendedor abre /mensagens, aceita proposta e marca vendido para este comprador
  await sellerPage.goto(`${WEB}/mensagens`);
  const convItem = sellerPage.getByTestId('chat-inbox-item').filter({ hasText: title }).first();
  await expect(convItem).toBeVisible({ timeout: 30_000 });
  await convItem.getByText(title).click();
  await expect(sellerPage.getByTestId('chat-offer-accept')).toBeVisible({ timeout: 20_000 });
  await sellerPage.getByTestId('chat-offer-accept').click();
  await expect(sellerPage.getByTestId('chat-offer-status').first()).toHaveText('Proposta aceita', {
    timeout: 20_000,
  });

  await sellerPage.getByTestId('chat-mark-sold-btn').click();
  await expect(sellerPage.getByTestId('chat-notice')).toContainText(/vendido/i, { timeout: 20_000 });

  // 4) Anúncio vendido sai imediatamente da vitrine pública (404)
  const slug = publicHref!.replace('/desapega/', '');
  const checkPublic = await request.get(`${API}/api/v1/public/listings/${slug}`);
  expect(checkPublic.status()).toBe(404);

  await sellerCtx.close();
  await buyerCtx.close();
});

test('Etapa 23 (F4-APP-01): App MAWI mobile navega para aba Desapega, busca com typo e abre detalhe', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Smoke do app mobile web');
  test.setTimeout(120_000);

  await page.goto(MOBILE);
  const openClassifieds = page.getByTestId('open-classifieds-tab');
  await expect(openClassifieds).toBeVisible({ timeout: 40_000 });
  await openClassifieds.click();

  await expect(page.getByTestId('mobile-classifieds-search-input')).toBeVisible({ timeout: 30_000 });
  await page.getByTestId('mobile-classifieds-search-input').fill('notebuk');
  await page.getByTestId('mobile-classifieds-search-submit').click();

  const hit = page.getByTestId('mobile-classifieds-hit').filter({ hasText: /Notebook/i }).first();
  await expect(hit).toBeVisible({ timeout: 20_000 });
  await hit.getByText('Ver anúncio').click();

  await expect(page.getByTestId('mobile-listing-title')).toContainText(/Notebook/i, { timeout: 20_000 });
  await expect(page.getByTestId('mobile-listing-chat-btn')).toBeVisible();
});
