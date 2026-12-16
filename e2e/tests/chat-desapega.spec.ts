import { expect, test, type Page } from '@playwright/test';

/**
 * Etapa 20 (SPEC-CHT-001 / F4-BE-02 — Chat do Desapega):
 * - Comprador abre conversa a partir de /desapega/[slug].
 * - Envia mensagem com "paga por fora no Pix" -> mensagem é entregue com alerta de segurança (RN-TNS-04).
 * - Comprador envia proposta de preço; vendedor abre /mensagens, aceita a proposta e marca como vendido para o comprador!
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
    body: JSON.stringify({ phone, code, app: 'consumer', deviceId: `e2e-chat-${phone}`, deviceName: 'E2E', platform: 'web' }),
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

test('Etapa 20 (SPEC-CHT-001): chat no anúncio, alerta RN-TNS-04, proposta aceita e vendido para o comprador', async ({ browser, request }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Fluxo E2E Chat executado no projeto desktop');
  test.setTimeout(240_000);

  const sellerPhone = randomPhone();
  const buyerPhone = randomPhone();
  const suffix = Date.now().toString().slice(-6);

  // Vendedor publica um anúncio legítimo via API
  const sellerAuth = await apiLogin(sellerPhone);
  const cats = (await (await request.get(`${API}/api/v1/public/categories?vertical=classifieds`)).json()) as Array<{ id: string; name: string }>;
  const sportsCat = cats.find((c) => c.name === 'Esportes e lazer')!.id;

  const title = `Bicicleta Ergometrica ${suffix}`;
  const draft = (await (await request.post(`${API}/api/v1/me/listings`, {
    headers: { Authorization: `Bearer ${sellerAuth.accessToken}` },
    data: {
      categoryId: sportsCat,
      title,
      description: 'Bicicleta ergométrica silenciosa com painel digital funcionando perfeitamente.',
      priceCents: 70_000,
      condition: 'like_new',
      acceptsTrade: false,
      attributes: {},
      city: 'Cidade Exemplo',
      state: 'SP',
      district: 'Centro',
    },
  })).json()) as { id: string; slug: string };

  await request.post(`${API}/api/v1/me/listings/${draft.id}/photos`, {
    headers: { Authorization: `Bearer ${sellerAuth.accessToken}` },
    multipart: { file: { name: 'bike.png', mimeType: 'image/png', buffer: TINY_PNG } },
  });
  const pub = (await (await request.post(`${API}/api/v1/me/listings/${draft.id}/publish`, {
    headers: { Authorization: `Bearer ${sellerAuth.accessToken}` },
  })).json()) as { slug: string; status: string };
  expect(pub.status).toBe('published');

  // Comprador entra no site, abre /desapega/[slug] e inicia chat
  const buyerCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const buyerPage = await buyerCtx.newPage();
  await uiSignIn(buyerPage, `${WEB}/entrar?next=${encodeURIComponent(`/desapega/${pub.slug}`)}`, buyerPhone);
  await expect(buyerPage).toHaveURL(new RegExp(`/desapega/${pub.slug}$`), { timeout: 60_000 });

  await buyerPage.getByTestId('start-chat-btn').click();
  await expect(buyerPage).toHaveURL(/\/mensagens\/.+/, { timeout: 60_000 });

  // Envia mensagem com pedido de pagamento fora -> alerta de segurança aparece (RN-TNS-04)
  await buyerPage.getByTestId('chat-input').fill('Posso fazer paga por fora no Pix agora?');
  await buyerPage.getByTestId('chat-send-btn').click();
  await expect(buyerPage.getByTestId('chat-safety-alert')).toBeVisible({ timeout: 20_000 });

  // Comprador envia proposta de R$ 600,00
  await buyerPage.getByTestId('chat-offer-price').fill('600,00');
  await buyerPage.getByTestId('chat-offer-send-btn').click();
  await expect(buyerPage.getByTestId('chat-offer-status').first()).toHaveText('Proposta pendente', { timeout: 20_000 });

  // Vendedor entra em /mensagens, abre a conversa, aceita a proposta e marca como vendido!
  const sellerCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const sellerPage = await sellerCtx.newPage();
  await uiSignIn(sellerPage, `${WEB}/entrar?next=/mensagens`, sellerPhone);
  await expect(sellerPage).toHaveURL(/\/mensagens/, { timeout: 60_000 });

  const inboxItem = sellerPage.getByTestId('chat-inbox-item').filter({ hasText: title }).first();
  await expect(inboxItem).toBeVisible({ timeout: 20_000 });
  await inboxItem.getByText(title).click();
  await expect(sellerPage).toHaveURL(/\/mensagens\/.+/, { timeout: 60_000 });

  await sellerPage.getByTestId('chat-offer-accept').click();
  await expect(sellerPage.getByTestId('chat-offer-status').first()).toHaveText('Proposta aceita', { timeout: 20_000 });

  await sellerPage.getByTestId('chat-mark-sold-btn').click();
  await expect(sellerPage.getByTestId('chat-notice')).toContainText(/vendido/i, { timeout: 20_000 });

  // Confirma que o comprador também vê a proposta aceita e que o anúncio saiu da vitrine (404)
  await expect(buyerPage.getByTestId('chat-offer-status').first()).toHaveText('Proposta aceita', { timeout: 20_000 });
  const afterSold = await request.get(`${WEB}/desapega/${pub.slug}`);
  expect(afterSold.status()).toBe(404);

  await buyerCtx.close();
  await sellerCtx.close();
});
