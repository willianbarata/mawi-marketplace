import crypto from 'node:crypto';
import http from 'node:http';
import { expect, test, type Page } from '@playwright/test';

/**
 * SPEC-PRT-001 (CA-PRT-08 — F3-BE-04):
 * Cliente integrador completo em E2E:
 * 1) Operadora (Olívia) cadastra aplicação parceira no Backoffice e obtém client_id, client_secret e webhook_secret.
 * 2) Lojista (José — Bazar Central) aprova consentimento OAuth 2.0 + PKCE (S256) na tela /integracoes/autorizar do Portal.
 * 3) Integrador troca o código + code_verifier por access_token e envia produto de varejo pela API de Parceiros.
 * 4) Portal exibe banner RN-INT-01 (catálogo somente leitura) na aba Produtos com o item sincronizado.
 * 5) Consumidora (Ana) compra o produto sincronizado; receptor HTTP local recebe o webhook `order.created` assinado com HMAC-SHA256.
 * 6) Integrador valida a assinatura HMAC-SHA256 e aceita o pedido pela API de Parceiros.
 * 7) José vê a conexão e entrega no painel "Integrações" do Portal, desconecta (RN-INT-03) e o token falha com 401 mantendo o catálogo.
 */

const API = 'http://localhost:5180';
const PORTAL = 'http://localhost:3101';
const BACKOFFICE = 'http://localhost:3102';
const BAZAR_ID = '01938c4e-0000-7000-8000-00005e11e004';

interface ReceivedWebhook {
  eventType: string;
  deliveryId: string;
  timestamp: string;
  signature: string;
  rawBody: string;
}

function base64Url(buf: Buffer): string {
  return buf.toString('base64').replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/g, '');
}

function verifyHmacSignature(secret: string, header: string, rawBody: string): boolean {
  const parts = Object.fromEntries(
    header
      .split(',')
      .map((p) => p.trim())
      .map((p) => {
        const idx = p.indexOf('=');
        return idx > 0 ? [p.slice(0, idx), p.slice(idx + 1)] : [p, ''];
      }),
  );
  if (!parts.t || !parts.v1) return false;
  const expected = crypto.createHmac('sha256', secret).update(`${parts.t}.${rawBody}`).digest('hex');
  return crypto.timingSafeEqual(Buffer.from(parts.v1, 'utf8'), Buffer.from(expected, 'utf8'));
}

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
    body: JSON.stringify({ phone, code, app, deviceId: `e2e-prt-${phone}`, deviceName: 'E2E', platform: 'web' }),
  });
  return (await resp.json()) as { accessToken: string };
}

async function signInUi(page: Page, url: string, phone: string, clearStorage = true) {
  await page.goto(url);
  if (clearStorage) {
    await page.evaluate(() => localStorage.clear());
    await page.goto(url);
  }
  await page.getByLabel('Celular com DDD').fill(phone);
  await page.getByRole('button', { name: 'Receber código' }).click();
  const hint = page.getByText(/Ambiente de desenvolvimento — código: \d{6}/);
  await expect(hint).toBeVisible({ timeout: 60_000 });
  const code = (await hint.textContent())!.match(/\d{6}/)![0];
  await page.getByLabel('Código').fill(code);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
}

test('CA-PRT-08 (SPEC-PRT-001): cliente parceiro vincula via OAuth PKCE, envia catálogo, recebe webhook HMAC e desvincula', async ({ browser }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Contas demo compartilhadas entre projetos');
  test.setTimeout(240_000);

  // Servidor HTTP local efêmero: recebe callback OAuth e webhooks assinados.
  const webhooks: ReceivedWebhook[] = [];
  let oauthCode: string | null = null;
  let oauthState: string | null = null;

  const server = http.createServer((req, res) => {
    const url = new URL(req.url ?? '/', 'http://127.0.0.1');
    if (req.method === 'GET' && url.pathname === '/oauth/callback') {
      oauthCode = url.searchParams.get('code');
      oauthState = url.searchParams.get('state');
      res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
      res.end('<html><body><h1 data-testid="oauth-done">OAuth concluído</h1></body></html>');
      return;
    }

    if (req.method === 'POST' && url.pathname === '/webhook') {
      const chunks: Buffer[] = [];
      req.on('data', (c: Buffer) => chunks.push(c));
      req.on('end', () => {
        webhooks.push({
          eventType: String(req.headers['x-mawi-event'] ?? ''),
          deliveryId: String(req.headers['x-mawi-delivery'] ?? ''),
          timestamp: String(req.headers['x-mawi-timestamp'] ?? ''),
          signature: String(req.headers['x-mawi-signature'] ?? ''),
          rawBody: Buffer.concat(chunks).toString('utf8'),
        });
        res.writeHead(200, { 'Content-Type': 'application/json' });
        res.end('{"ok":true}');
      });
      return;
    }

    res.writeHead(404);
    res.end();
  });

  await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', () => resolve()));
  const address = server.address();
  if (!address || typeof address === 'string') throw new Error('Falha ao abrir porta local');
  const localBase = `http://127.0.0.1:${address.port}`;
  const redirectUri = `${localBase}/oauth/callback`;
  const webhookUrl = `${localBase}/webhook`;

  const backofficeCtx = await browser.newContext();
  const portalCtx = await browser.newContext();
  try {
    // 1) Backoffice: Olívia cadastra aplicação parceira e lê os segredos exibidos uma única vez.
    const boPage = await backofficeCtx.newPage();
    await signInUi(boPage, BACKOFFICE, '11900000001');
    await boPage.getByRole('tab', { name: 'Parceiros' }).click();

    const suffix = Date.now().toString(36);
    const appName = `ERP E2E ${suffix}`;
    await boPage.getByLabel('Nome da aplicação').fill(appName);
    await boPage.getByLabel('Identificador (slug)').fill(`erp-e2e-${suffix}`);
    await boPage.getByLabel('Redirect URIs (uma por linha)').fill(redirectUri);
    await boPage.getByLabel('URL de webhook (opcional)').fill(webhookUrl);
    await boPage.getByRole('button', { name: 'Cadastrar aplicação' }).click();

    const secretsBox = boPage.getByTestId('partner-created-secrets');
    await expect(secretsBox).toBeVisible({ timeout: 20_000 });
    const codes = await secretsBox.locator('code').allTextContents();
    expect(codes.length).toBe(3);
    const [clientId, clientSecret, webhookSecret] = codes.map((c) => c.trim());
    expect(clientId).toMatch(/^mawi_app_/);
    expect(clientSecret).toMatch(/^mawi_sec_/);
    expect(webhookSecret).toMatch(/^whsec_/);

    // 2) Portal: José aprova consentimento OAuth 2.0 + PKCE (S256) para o Bazar Central.
    const verifier = base64Url(crypto.randomBytes(40));
    const challenge = base64Url(crypto.createHash('sha256').update(verifier).digest());
    const state = `st-${suffix}`;
    const consentUrl =
      `${PORTAL}/integracoes/autorizar` +
      `?client_id=${encodeURIComponent(clientId)}` +
      `&redirect_uri=${encodeURIComponent(redirectUri)}` +
      `&scope=${encodeURIComponent('catalog:read catalog:write stock:write orders:read orders:write store:write finance:read')}` +
      `&state=${encodeURIComponent(state)}` +
      `&code_challenge=${encodeURIComponent(challenge)}` +
      `&code_challenge_method=S256` +
      `&seller_id=${encodeURIComponent(BAZAR_ID)}`;

    const portalPage = await portalCtx.newPage();
    await signInUi(portalPage, consentUrl, '11900000013');
    await expect(portalPage.getByTestId('oauth-consent-card')).toBeVisible({ timeout: 30_000 });
    await expect(portalPage.getByText(appName)).toBeVisible();
    await portalPage.getByTestId('oauth-approve-btn').click();
    await expect(portalPage.getByTestId('oauth-done')).toBeVisible({ timeout: 20_000 });

    expect(oauthCode).toBeTruthy();
    expect(oauthState).toBe(state);

    // 3) Integrador troca authorization_code + code_verifier por access_token.
    const tokenResp = await fetch(`${API}/api/v1/partners/oauth/token`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        grantType: 'authorization_code',
        clientId,
        clientSecret,
        code: oauthCode,
        redirectUri,
        codeVerifier: verifier,
        refreshToken: null,
      }),
    });
    expect(tokenResp.status).toBe(200);
    const tokens = (await tokenResp.json()) as { accessToken: string; refreshToken: string; sellerId: string };
    expect(tokens.accessToken).toMatch(/^mpat_/);
    expect(tokens.sellerId).toBe(BAZAR_ID);

    // Garante Bazar Central aberto pela API de Parceiros (escopo store:write).
    const openResp = await fetch(`${API}/api/v1/partners/v1/store/status`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        Authorization: `Bearer ${tokens.accessToken}`,
        'Idempotency-Key': crypto.randomUUID(),
      },
      body: JSON.stringify({ action: 'open', pauseMinutes: null, reason: null }),
    });
    expect(openResp.status).toBe(200);

    // Descobre categoria de varejo e envia produto via API de Parceiros (catalog:write).
    const cats = (await (await fetch(`${API}/api/v1/public/categories?vertical=stores`)).json()) as Array<{
      id: string;
      name: string;
      children: Array<{ id: string; name: string }>;
    }>;
    const flatCats = cats.flatMap((c) => [c, ...(c.children ?? [])]);
    const utilCat = flatCats.find((c) => c.name.includes('Utilidades')) ?? flatCats[0];
    const productName = `Chaleira Elétrica Inox E2E ${suffix}`;
    const sku = `CHAL-${suffix.toUpperCase()}`;

    const upsertResp = await fetch(`${API}/api/v1/partners/v1/catalog/products/upsert`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        Authorization: `Bearer ${tokens.accessToken}`,
        'Idempotency-Key': crypto.randomUUID(),
      },
      body: JSON.stringify({
        categoryId: utilCat.id,
        name: productName,
        description: 'Produto sincronizado pelo cliente integrador E2E',
        brand: 'MAWI E2E',
        weightGrams: 850,
        widthCm: 18,
        heightCm: 22,
        lengthCm: 18,
        attributes: {},
        variants: [
          {
            sku,
            name: '1,7 L Inox',
            options: { cor: 'Inox' },
            barcode: null,
            priceCents: 11990,
            promoPriceCents: null,
            promoStartsAt: null,
            promoEndsAt: null,
            stockOnHand: 8,
            active: true,
          },
        ],
        publish: true,
      }),
    });
    expect(upsertResp.status).toBe(200);
    const syncedProduct = (await upsertResp.json()) as { id: string; variants: Array<{ id: string }> };

    // 4) Portal: na aba Produtos do Bazar Central, vê banner RN-INT-01 (somente leitura) e o produto sincronizado.
    await portalPage.goto(PORTAL);
    const storePicker = portalPage.getByRole('combobox');
    await expect(storePicker).toBeVisible({ timeout: 20_000 });
    await storePicker.click();
    await portalPage.getByRole('option', { name: /Bazar Central/ }).click();
    await portalPage.getByRole('tab', { name: 'Produtos' }).click();
    await expect(portalPage.getByTestId('catalog-managed-by-partner')).toBeVisible({ timeout: 20_000 });
    await expect(portalPage.getByText(productName)).toBeVisible();

    // 5) Consumidora (Ana) compra o produto sincronizado (retirada na loja) e paga Pix.
    const ana = await apiLogin('11900000014', 'consumer');
    const anaHeaders = { 'Content-Type': 'application/json', Authorization: `Bearer ${ana.accessToken}` };
    await fetch(`${API}/api/v1/me/market/cart`, { method: 'DELETE', headers: anaHeaders });
    expect(
      (
        await fetch(`${API}/api/v1/me/market/cart/lines`, {
          method: 'PUT',
          headers: anaHeaders,
          body: JSON.stringify({ productId: syncedProduct.id, variantId: syncedProduct.variants[0].id, quantity: 1 }),
        })
      ).status,
    ).toBe(200);
    expect(
      (
        await fetch(`${API}/api/v1/me/market/cart/stores/${BAZAR_ID}/fulfillment`, {
          method: 'PUT',
          headers: anaHeaders,
          body: JSON.stringify({ fulfillmentMode: 'pickup' }),
        })
      ).status,
    ).toBe(200);

    const checkoutResp = await fetch(`${API}/api/v1/me/checkouts`, {
      method: 'POST',
      headers: { ...anaHeaders, 'Idempotency-Key': crypto.randomUUID() },
      body: JSON.stringify({ addressId: null, paymentMethod: 'pix' }),
    });
    expect(checkoutResp.status).toBe(201);
    const checkout = (await checkoutResp.json()) as { checkoutId: string; orders: Array<{ orderId: string }> };
    const orderId = checkout.orders[0].orderId;

    const paymentResp = await fetch(`${API}/api/v1/me/checkouts/${checkout.checkoutId}/payment`, {
      method: 'POST',
      headers: { ...anaHeaders, 'Idempotency-Key': crypto.randomUUID() },
      body: JSON.stringify({ cardToken: null }),
    });
    expect(paymentResp.status).toBe(201);
    const payment = (await paymentResp.json()) as { id: string };
    expect((await fetch(`${API}/api/v1/dev/payments/${payment.id}/pay`, { method: 'POST' })).status).toBe(204);

    // 6) Aguarda entrega do webhook `order.created` (worker roda a cada 5 s) e valida assinatura HMAC-SHA256.
    await expect
      .poll(() => webhooks.find((w) => w.eventType === 'order.created' && w.rawBody.includes(orderId)), {
        timeout: 30_000,
        intervals: [500, 1000],
      })
      .toBeTruthy();

    const orderWebhook = webhooks.find((w) => w.eventType === 'order.created' && w.rawBody.includes(orderId))!;
    expect(verifyHmacSignature(webhookSecret, orderWebhook.signature, orderWebhook.rawBody)).toBe(true);

    // Integrador aceita o pedido pela API de Parceiros (orders:write).
    const acceptResp = await fetch(`${API}/api/v1/partners/v1/orders/${orderId}/accept`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        Authorization: `Bearer ${tokens.accessToken}`,
        'Idempotency-Key': crypto.randomUUID(),
      },
      body: JSON.stringify({ prepMinutes: 25 }),
    });
    expect(acceptResp.status).toBe(200);
    const acceptedOrder = (await acceptResp.json()) as { status: string };
    expect(acceptedOrder.status).toBe('accepted');

    // 7) Portal -> Integrações: vê conexão + webhook entregue e desconecta (RN-INT-03).
    await portalPage.getByRole('tab', { name: 'Integrações' }).click();
    await expect(portalPage.getByTestId('integrations-tab')).toBeVisible();
    await expect(portalPage.getByTestId('partner-connection-card').filter({ hasText: appName })).toBeVisible();
    await expect(portalPage.getByTestId('partner-webhook-row').filter({ hasText: 'order.created' }).first()).toBeVisible();

    await portalPage.getByTestId('partner-connection-card').filter({ hasText: appName }).getByTestId('disconnect-partner-btn').click();
    await portalPage.getByTestId('confirm-disconnect-partner').click();
    await expect(portalPage.getByText(/Integração desconectada/)).toBeVisible({ timeout: 15_000 });

    // Token revogado imediatamente -> 401; produto permanece no catálogo.
    const afterRevoke = await fetch(`${API}/api/v1/partners/v1/catalog/products`, {
      headers: { Authorization: `Bearer ${tokens.accessToken}` },
    });
    expect(afterRevoke.status).toBe(401);

    await portalPage.getByRole('tab', { name: 'Produtos' }).click();
    await expect(portalPage.getByTestId('catalog-managed-by-partner')).toHaveCount(0);
    await expect(portalPage.getByText(productName)).toBeVisible();
  } finally {
    await backofficeCtx.close();
    await portalCtx.close();
    await new Promise<void>((resolve) => server.close(() => resolve()));
  }
});
