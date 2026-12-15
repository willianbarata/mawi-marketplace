import { expect, test, type Page } from '@playwright/test';

/**
 * SPEC-SEL-003 (pendência F1-BE-02 — Identidade visual da loja):
 * - Portal do Parceiro: recusa imagem inválida, envia logo e capa válidas, exibe prévias, remove e reenvia capa.
 * - Site (apps/web): exibe logo e capa na home e em /lojas/[slug], e SSR HTML traz og:image e JSON-LD Restaurant.logo.
 * - Backoffice: operadora vê logo e capa no detalhe de revisão da loja.
 */

const WEB = 'http://localhost:3100';
const PORTAL = 'http://localhost:3101';
const BACKOFFICE = 'http://localhost:3102';
const SLUG = 'pizzaria-forno-da-praca-11e001';

// PNG 2x2 válido.
const TINY_PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==',
  'base64',
);

async function signInWeb(page: Page, url: string, phone: string) {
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

test('SPEC-SEL-003: upload de logo e capa no Portal, recusa de arquivo inválido, vitrine no Site e revisão no Backoffice', async ({ browser, request }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Conta demo compartilhada entre projetos');
  test.setTimeout(180_000);

  // 1) Portal do Parceiro: Marina entra e abre a aba Dados da loja.
  const portal = await (await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } })).newPage();
  await signInWeb(portal, PORTAL, '11900000011');
  await portal.getByRole('tab', { name: 'Dados' }).click();
  await expect(portal.getByTestId('store-branding')).toBeVisible({ timeout: 25_000 });

  // Arquivo inválido disfarçado de PNG é recusado com alerta de erro (CA-SEL3-02).
  await portal.getByTestId('branding-logo-input').setInputFiles({
    name: 'falso.png',
    mimeType: 'image/png',
    buffer: Buffer.from('isto nao e uma imagem valida'),
  });
  await expect(portal.getByTestId('branding-error')).toBeVisible({ timeout: 15_000 });

  // Envio de logo e capa válidas atualiza prévias com URLs públicas (CA-SEL3-01).
  await portal.getByTestId('branding-logo-input').setInputFiles({
    name: 'logo.png',
    mimeType: 'image/png',
    buffer: TINY_PNG,
  });
  await expect(portal.getByTestId('branding-error')).toHaveCount(0);
  await expect(portal.getByTestId('branding-logo-preview')).toBeVisible({ timeout: 15_000 });
  await expect(portal.getByTestId('branding-logo-preview')).toHaveAttribute('src', /\/api\/v1\/files\/public\/sellers\//);

  await portal.getByTestId('branding-cover-input').setInputFiles({
    name: 'capa.png',
    mimeType: 'image/png',
    buffer: TINY_PNG,
  });
  await expect(portal.getByTestId('branding-cover-preview')).toBeVisible({ timeout: 15_000 });
  await expect(portal.getByTestId('branding-cover-preview')).toHaveAttribute('src', /\/api\/v1\/files\/public\/sellers\//);

  // 2) Site público (apps/web): home e página da loja exibem logo e capa; SSR traz og:image e JSON-LD logo (CA-SEL3-06).
  const webPage = await (await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } })).newPage();
  await webPage.goto(WEB);
  const pizzariaCard = webPage.getByTestId('home-store-card').filter({ hasText: 'Pizzaria Forno da Praça' }).first();
  await expect(pizzariaCard).toBeVisible({ timeout: 30_000 });
  await expect(pizzariaCard.getByTestId('home-store-logo')).toBeVisible();
  await expect(pizzariaCard.getByTestId('home-store-cover')).toBeVisible();

  await pizzariaCard.click();
  await expect(webPage).toHaveURL(new RegExp(`/lojas/${SLUG}`), { timeout: 45_000 });
  await expect(webPage.getByTestId('store-logo')).toBeVisible({ timeout: 20_000 });
  await expect(webPage.getByTestId('store-cover')).toBeVisible({ timeout: 20_000 });

  const logoLoaded = await webPage.getByTestId('store-logo').evaluate((img: HTMLImageElement) => img.complete && img.naturalWidth > 0);
  const coverLoaded = await webPage.getByTestId('store-cover').evaluate((img: HTMLImageElement) => img.complete && img.naturalWidth > 0);
  expect(logoLoaded).toBeTruthy();
  expect(coverLoaded).toBeTruthy();

  const ssrHtml = await (await request.get(`${WEB}/lojas/${SLUG}`)).text();
  expect(ssrHtml).toMatch(/<meta property="og:image" content="[^"]*\/api\/v1\/files\/public\/sellers\//);
  expect(ssrHtml).toContain('"logo":"');

  // 3) Backoffice: Olívia confere logo e capa no detalhe da loja aprovada (CA-SEL3-06).
  const backoffice = await (await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } })).newPage();
  await signInWeb(backoffice, BACKOFFICE, '11900000001');
  await backoffice.getByLabel('Situação').click();
  await backoffice.getByRole('option', { name: 'Aprovada' }).click();
  await backoffice.getByText('Pizzaria Forno da Praça').first().click();
  await expect(backoffice.getByTestId('review-branding')).toBeVisible({ timeout: 20_000 });
  await expect(backoffice.getByTestId('review-logo')).toBeVisible();
  await expect(backoffice.getByTestId('review-cover')).toBeVisible();

  // 4) Remoção de capa no Portal exibe estado vazio e reenvio restaura (CA-SEL3-03).
  await portal.getByTestId('branding-cover-remove').click();
  await expect(portal.getByTestId('branding-cover-empty')).toBeVisible({ timeout: 15_000 });
  await portal.getByTestId('branding-cover-input').setInputFiles({
    name: 'capa-restaurada.png',
    mimeType: 'image/png',
    buffer: TINY_PNG,
  });
  await expect(portal.getByTestId('branding-cover-preview')).toBeVisible({ timeout: 15_000 });
});
