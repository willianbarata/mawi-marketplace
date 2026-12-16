import { expect, test, type Page } from '@playwright/test';

/**
 * Etapa 22 (SPEC-ADS-001 / F4-BE-05 — Módulo ads: destaques e Plano Profissional):
 * - Anunciante publica um anúncio e impulsiona na Vitrine 3 d a partir de /meus-anuncios.
 * - Valida carrossel "Vitrine da cidade" e selo "Destaque" (RN-CLS-12) em /desapega.
 * - Assina o Plano Profissional em /desapega/profissional e valida painel de estatísticas e histórico de pedidos.
 */

const API = 'http://localhost:5180';
const WEB = 'http://localhost:3100';

const TINY_PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==',
  'base64',
);

function randomPhone(): string {
  return `119${Math.floor(10_000_000 + Math.random() * 89_000_000)}`;
}

async function apiLogin(phone: string): Promise<{ accessToken: string }> {
  await fetch(`${API}/api/v1/auth/otp`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ phone }),
  });
  const { code } = (await (await fetch(`${API}/api/v1/dev/otp?phone=${phone}`)).json()) as { code: string };
  const resp = await fetch(`${API}/api/v1/auth/otp/verify`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ phone, code, app: 'consumer', deviceId: `e2e-ads-${phone}`, deviceName: 'E2E', platform: 'web' }),
  });
  return (await resp.json()) as { accessToken: string };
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

test('Etapa 22 (SPEC-ADS-001): impulsionar na Vitrine (RN-CLS-12) e assinar Plano Profissional', async ({ page, request }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Fluxo E2E Ads executado no projeto desktop');
  test.setTimeout(240_000);

  const sellerPhone = randomPhone();
  const suffix = Date.now().toString().slice(-5);
  const title = `Sofa Retratil Vitrine ${suffix}`;

  // Publica anúncio via API para agilizar
  const auth = await apiLogin(sellerPhone);
  const cats = (await (await request.get(`${API}/api/v1/public/categories?vertical=classifieds`)).json()) as Array<{ id: string; name: string; children?: Array<{ id: string; name: string }> }>;
  const moveisCat = cats.flatMap((c) => [c, ...(c.children ?? [])]).find((c) => c.name === 'Móveis')!.id;

  const draft = (await (await request.post(`${API}/api/v1/me/listings`, {
    headers: { Authorization: `Bearer ${auth.accessToken}` },
    data: {
      categoryId: moveisCat,
      title,
      description: 'Sofá retrátil 3 lugares super conservado para teste da vitrine de destaques.',
      priceCents: 120_000,
      condition: 'like_new',
      acceptsTrade: false,
      attributes: {},
      city: 'Cidade Exemplo',
      state: 'SP',
      district: 'Centro',
    },
  })).json()) as { id: string; slug: string };

  await request.post(`${API}/api/v1/me/listings/${draft.id}/photos`, {
    headers: { Authorization: `Bearer ${auth.accessToken}` },
    multipart: { file: { name: 'sofa.png', mimeType: 'image/png', buffer: TINY_PNG } },
  });
  const pub = (await (await request.post(`${API}/api/v1/me/listings/${draft.id}/publish`, {
    headers: { Authorization: `Bearer ${auth.accessToken}` },
  })).json()) as { status: string };
  expect(pub.status).toBe('published');

  // Entra em /meus-anuncios e impulsiona na Vitrine 3 d
  await uiSignIn(page, `${WEB}/entrar?next=/meus-anuncios`, sellerPhone);
  await expect(page).toHaveURL(/\/meus-anuncios/, { timeout: 60_000 });

  const myCard = page.getByTestId('my-listing-card').filter({ hasText: title }).first();
  await expect(myCard).toBeVisible({ timeout: 30_000 });
  await myCard.getByTestId('boost-showcase-btn').click();
  await expect(page.getByText(/Destaque ativado|Anúncio atualizado/i)).toBeVisible({ timeout: 15_000 });

  // Vai em /desapega e verifica o carrossel Vitrine da cidade + selo Destaque (RN-CLS-12)
  await page.goto(`${WEB}/desapega`);
  const showcase = page.getByTestId('classifieds-showcase');
  await expect(showcase).toBeVisible({ timeout: 60_000 });
  const showcaseCard = showcase.getByTestId('classifieds-showcase-card').filter({ hasText: title }).first();
  await expect(showcaseCard).toBeVisible({ timeout: 15_000 });
  await expect(showcaseCard.getByTestId('classifieds-highlight-badge')).toHaveText('Destaque');

  // Vai em /desapega/profissional, assina Plano Profissional e valida painel de estatísticas + pedidos
  await page.goto(`${WEB}/desapega/profissional`);
  await expect(page.getByTestId('pro-subscribe-btn')).toBeVisible({ timeout: 60_000 });
  await page.getByTestId('pro-subscribe-btn').click();
  await expect(page.getByTestId('pro-activated-notice')).toBeVisible({ timeout: 15_000 });
  await expect(page.getByTestId('pro-active-label')).toBeVisible({ timeout: 15_000 });
  await expect(page.getByTestId('pro-stats-panel')).toBeVisible({ timeout: 15_000 });
  await expect(page.getByTestId('ad-order-card').first()).toBeVisible({ timeout: 15_000 });
});
