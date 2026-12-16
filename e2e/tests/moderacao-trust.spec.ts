import { expect, test, type Page } from '@playwright/test';

/**
 * Etapa 19 (SPEC-TNS-001 / F4-BE-03 + F4-WEB-02 — Fluxo E2E 10 de docs/60):
 * 1) Anúncio com termo proibido ("Revólver") é recusado na publicação com motivo visível ao anunciante (RN-TNS-01).
 * 2) Anúncio válido recebe 3 denúncias de usuários distintos (a 3ª pela UI de /desapega/[slug]) e sai da vitrine (RN-TNS-03).
 * 3) Anunciante abre recurso em /meus-anuncios; operadora Olívia aprova o recurso na aba Moderação do Backoffice;
 *    anúncio volta a ficar publicado na vitrine!
 */

const API = 'http://localhost:5180';
const WEB = 'http://localhost:3100';
const BACKOFFICE = 'http://localhost:3102';

const TINY_PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==',
  'base64',
);

async function apiLogin(phone: string, app: string): Promise<{ accessToken: string; accountId: string }> {
  await fetch(`${API}/api/v1/auth/otp`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ phone }),
  });
  const { code } = (await (await fetch(`${API}/api/v1/dev/otp?phone=${phone}`)).json()) as { code: string };
  const resp = await fetch(`${API}/api/v1/auth/otp/verify`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ phone, code, app, deviceId: `e2e-trust-${phone}`, deviceName: 'E2E', platform: 'web' }),
  });
  return (await resp.json()) as { accessToken: string; accountId: string };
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

function randomPhone(): string {
  return `119${Math.floor(10_000_000 + Math.random() * 89_000_000)}`;
}

test('Etapa 19 (Fluxo 10): proibido recusado, 3 denúncias despublicam, recurso e aprovação no Backoffice', async ({ browser, request }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Fluxo E2E 10 executado no projeto desktop');
  test.setTimeout(240_000);

  const suffix = Date.now().toString().slice(-6);
  const sellerPhone = randomPhone();

  // Contexto 1: Anunciante no site (apps/web)
  const sellerCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const sellerPage = await sellerCtx.newPage();

  await uiSignIn(sellerPage, `${WEB}/entrar?next=/desapega/novo`, sellerPhone);
  await expect(sellerPage).toHaveURL(/\/desapega\/novo/, { timeout: 60_000 });

  // 1) Tenta publicar anúncio com termo proibido ("Revólver") -> recusado automaticamente (RN-TNS-01).
  await expect(sellerPage.getByTestId('listing-title')).toBeVisible({ timeout: 20_000 });
  const prohibitedTitle = `Revólver antigo colecionador ${suffix}`;
  await sellerPage.getByTestId('listing-title').fill(prohibitedTitle);
  await sellerPage.getByTestId('listing-description').fill('Peça antiga guardada há anos, apenas para teste de moderação.');
  await sellerPage.getByTestId('listing-price').fill('800,00');
  const marcaField = sellerPage.getByTestId('listing-attr-marca');
  if (await marcaField.isVisible().catch(() => false)) {
    await marcaField.fill('Taurus');
  }
  await sellerPage.getByTestId('listing-save-btn').click();
  await expect(sellerPage.getByTestId('listing-photos-card')).toBeVisible({ timeout: 20_000 });
  await sellerPage.getByTestId('listing-photo-input').setInputFiles({
    name: `proibido-${suffix}.png`,
    mimeType: 'image/png',
    buffer: TINY_PNG,
  });
  await expect(sellerPage.getByTestId('listing-publish-btn')).toBeEnabled({ timeout: 20_000 });
  await sellerPage.getByTestId('listing-publish-btn').click();

  // Motivo da recusa aparece imediatamente
  await expect(sellerPage.getByTestId('listing-form-error')).toContainText(/Armas de fogo/i, { timeout: 20_000 });

  // 2) Mesmo anunciante cria e publica um anúncio legítimo (via API com sua conta para agilizar o setup).
  const sellerAuth = await apiLogin(sellerPhone, 'consumer');
  const cats = (await (await request.get(`${API}/api/v1/public/categories?vertical=classifieds`)).json()) as Array<{ id: string; name: string }>;
  const sportsCat = cats.find((c) => c.name === 'Esportes e lazer')!.id;

  const validTitle = `Patinete Elétrico Urbano ${suffix}`;
  const createResp = await request.post(`${API}/api/v1/me/listings`, {
    headers: { Authorization: `Bearer ${sellerAuth.accessToken}` },
    data: {
      categoryId: sportsCat,
      title: validTitle,
      description: 'Patinete elétrico dobrável com bateria ótima, acompanha carregador original.',
      priceCents: 120_000,
      condition: 'like_new',
      acceptsTrade: false,
      attributes: {},
      city: 'Cidade Exemplo',
      state: 'SP',
      district: 'Centro',
    },
  });
  expect(createResp.status()).toBe(201);
  const validDraft = (await createResp.json()) as { id: string; slug: string };

  const photoResp = await request.post(`${API}/api/v1/me/listings/${validDraft.id}/photos`, {
    headers: { Authorization: `Bearer ${sellerAuth.accessToken}` },
    multipart: {
      file: { name: 'patinete.png', mimeType: 'image/png', buffer: TINY_PNG },
    },
  });
  expect(photoResp.status()).toBe(200);

  const pubResp = await request.post(`${API}/api/v1/me/listings/${validDraft.id}/publish`, {
    headers: { Authorization: `Bearer ${sellerAuth.accessToken}` },
  });
  expect(pubResp.status()).toBe(200);
  const pubDto = (await pubResp.json()) as { id: string; slug: string; status: string };
  expect(pubDto.status).toBe('published');

  // 2 denúncias distintas via API
  for (let i = 0; i < 2; i++) {
    const rep = await apiLogin(randomPhone(), 'consumer');
    const r = await request.post(`${API}/api/v1/trust/reports`, {
      headers: { Authorization: `Bearer ${rep.accessToken}` },
      data: { targetType: 'listing', targetId: validDraft.id, reason: 'scam', details: `Denúncia ${i + 1}` },
    });
    expect(r.status()).toBe(201);
  }

  // 3ª denúncia distinta pela UI de /desapega/[slug] -> despublica automaticamente (RN-TNS-03)!
  const reporterCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const reporterPage = await reporterCtx.newPage();
  const thirdReporterPhone = randomPhone();
  await uiSignIn(reporterPage, `${WEB}/entrar?next=${encodeURIComponent(`/desapega/${pubDto.slug}`)}`, thirdReporterPhone);
  await expect(reporterPage).toHaveURL(new RegExp(`/desapega/${pubDto.slug}$`), { timeout: 60_000 });
  await reporterPage.getByTestId('report-listing-open-btn').click();
  await reporterPage.getByTestId('report-details-input').fill('Terceira denúncia para revisão.');
  await reporterPage.getByTestId('report-submit-btn').click();
  await expect(reporterPage.getByTestId('report-listing-success')).toContainText(/retirado temporariamente para revisão/i, { timeout: 20_000 });
  await reporterCtx.close();

  // Confirma que saiu da vitrine pública (404)
  const whileUnderReview = await request.get(`${WEB}/desapega/${pubDto.slug}`);
  expect(whileUnderReview.status()).toBe(404);

  // 3) Anunciante abre /meus-anuncios e envia recurso!
  await sellerPage.goto(`${WEB}/meus-anuncios`);
  const myCard = sellerPage.getByTestId('my-listing-card').filter({ hasText: validTitle }).first();
  await expect(myCard).toBeVisible({ timeout: 30_000 });
  await expect(myCard.getByTestId('my-listing-status')).toHaveText('Em análise');
  await myCard.getByTestId('my-listing-appeal-open').click();
  await myCard.getByTestId('my-listing-appeal-input').fill('O patinete é meu, tenho nota fiscal de compra e fotos reais.');
  await myCard.getByTestId('my-listing-appeal-submit').click();
  await expect(myCard.getByTestId('my-listing-appeal-badge')).toHaveText('Recurso em análise', { timeout: 20_000 });
  await sellerCtx.close();

  // 4) Operadora Olívia entra no Backoffice, abre aba Moderação e aprova o recurso!
  const boCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const boPage = await boCtx.newPage();
  await uiSignIn(boPage, BACKOFFICE, '11900000001');
  await expect(boPage.getByRole('tab', { name: 'Moderação' })).toBeVisible({ timeout: 45_000 });
  await boPage.getByRole('tab', { name: 'Moderação' }).click();
  await expect(boPage.getByTestId('trust-admin')).toBeVisible({ timeout: 20_000 });

  const appealCard = boPage.getByTestId('moderation-appeal-card').filter({ hasText: validDraft.id }).first();
  await expect(appealCard).toBeVisible({ timeout: 20_000 });
  await appealCard.getByTestId('appeal-decision-note').fill('Documentação conferida, anúncio liberado.');
  await appealCard.getByTestId('appeal-approve-btn').click();
  await expect(appealCard).toHaveCount(0, { timeout: 20_000 });
  await boCtx.close();

  // 5) Anúncio voltou à vitrine pública (200)!
  const afterApproved = await request.get(`${WEB}/desapega/${pubDto.slug}`);
  expect(afterApproved.status()).toBe(200);
});
