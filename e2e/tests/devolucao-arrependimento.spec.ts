import { expect, test, type Page } from '@playwright/test';

/**
 * SPEC-MKT-002 (E2E fluxo 7 — docs/60 §2):
 * - Consumidora (Ana) compra produto de varejo no Bazar Central (retirada na loja) e paga Pix.
 * - No Portal, José (Bazar Central) aceita, marca pronto e confirma a retirada com o código de 4 dígitos (Delivered).
 * - Consumidora abre /pedidos/[id], solicita direito de arrependimento (CDC art. 49) -> aprovação automática -> sinaliza devolução.
 * - José abre a aba "Devoluções" no Portal e confirma recebimento e reembolso (com reposição de estoque).
 * - Consumidora vê status "Reembolsado" e aviso de reembolso concluído em /pedidos/[id].
 */

const API = 'http://localhost:5180';
const WEB = 'http://localhost:3100';
const PORTAL = 'http://localhost:3101';
const BAZAR_ID = '01938c4e-0000-7000-8000-00005e11e004';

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
    body: JSON.stringify({ phone, code, app, deviceId: `e2e-ret-${phone}`, deviceName: 'E2E', platform: 'web' }),
  });
  return (await resp.json()) as { accessToken: string };
}

async function signInUi(page: Page, url: string, phone: string) {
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

test('Fluxo 7 (SPEC-MKT-002): retirada na loja com código e arrependimento em Lojas até o reembolso', async ({ browser }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Contas demo compartilhadas entre projetos');
  test.setTimeout(240_000);

  // 1) Garante Bazar Central aberto e cria pedido pago em modo pickup via API.
  const jose = await apiLogin('11900000013', 'partner');
  const joseHeaders = {
    'Content-Type': 'application/json',
    Authorization: `Bearer ${jose.accessToken}`,
    'X-Seller-Id': BAZAR_ID,
    'Idempotency-Key': crypto.randomUUID(),
  };
  await fetch(`${API}/api/v1/seller/resume`, { method: 'POST', headers: joseHeaders, body: '{}' });
  await fetch(`${API}/api/v1/seller/reopen`, { method: 'POST', headers: joseHeaders, body: '{}' });

  const sellers = (await (await fetch(`${API}/api/v1/public/sellers`)).json()) as Array<{ slug: string; tradeName: string }>;
  const bazar = sellers.find((s) => s.tradeName.includes('Bazar Central'))!;
  expect(bazar).toBeTruthy();

  const catalog = (await (await fetch(`${API}/api/v1/public/sellers/${bazar.slug}/products`)).json()) as {
    products: Array<{ id: string; name: string; variants: Array<{ id: string; availableStock: number }> }>;
  };
  const garrafa = catalog.products.find((p) => p.name.includes('Garrafa')) ?? catalog.products[0];
  expect(garrafa).toBeTruthy();

  const ana = await apiLogin('11900000014', 'consumer');
  const anaHeaders = { 'Content-Type': 'application/json', Authorization: `Bearer ${ana.accessToken}` };
  await fetch(`${API}/api/v1/me/market/cart`, { method: 'DELETE', headers: anaHeaders });
  expect(
    (
      await fetch(`${API}/api/v1/me/market/cart/lines`, {
        method: 'PUT',
        headers: anaHeaders,
        body: JSON.stringify({ productId: garrafa.id, variantId: garrafa.variants[0].id, quantity: 1 }),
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

  const placeResp = await fetch(`${API}/api/v1/me/checkouts`, {
    method: 'POST',
    headers: { ...anaHeaders, 'Idempotency-Key': crypto.randomUUID() },
    body: JSON.stringify({ addressId: null, paymentMethod: 'pix' }),
  });
  expect(placeResp.status).toBe(201);
  const placed = (await placeResp.json()) as { checkoutId: string; orders: Array<{ orderId: string; number: number }> };
  const orderId = placed.orders[0].orderId;
  const orderNumber = placed.orders[0].number;

  const payStart = await fetch(`${API}/api/v1/me/checkouts/${placed.checkoutId}/payment`, {
    method: 'POST',
    headers: { ...anaHeaders, 'Idempotency-Key': crypto.randomUUID() },
    body: JSON.stringify({}),
  });
  expect(payStart.status).toBe(201);
  const charge = (await payStart.json()) as { id: string };
  expect((await fetch(`${API}/api/v1/dev/payments/${charge.id}/pay`, { method: 'POST' })).status).toBe(204);

  const orderDetail = (await (await fetch(`${API}/api/v1/me/orders/${orderId}`, { headers: anaHeaders })).json()) as {
    deliveryCode: string;
  };
  expect(orderDetail.deliveryCode).toMatch(/^\d{4}$/);

  // 2) José (Portal / Bazar Central) vê métricas, aceita, marca pronto e confirma retirada com código de 4 dígitos.
  const portalCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const portal = await portalCtx.newPage();
  await signInUi(portal, PORTAL, '11900000013');
  const storeSelect = portal.getByRole('combobox', { name: /Loja/ });
  await expect(storeSelect).toBeVisible({ timeout: 25_000 });
  if (!(await storeSelect.textContent())?.includes('Bazar Central')) {
    await storeSelect.click();
    await portal.getByRole('option', { name: /Bazar Central/ }).click();
  }

  await expect(portal.getByTestId('seller-order-metrics')).toBeVisible({ timeout: 20_000 });
  const orderCard = portal.getByTestId('seller-order').filter({ hasText: `#${orderNumber}` }).first();
  await expect(orderCard).toBeVisible({ timeout: 30_000 });
  await orderCard.getByRole('button', { name: 'Aceitar' }).click();
  await expect(orderCard.getByRole('button', { name: 'Pronto' })).toBeVisible({ timeout: 20_000 });
  await orderCard.getByRole('button', { name: 'Pronto' }).click();
  await expect(orderCard.getByTestId('pickup-code-input')).toBeVisible({ timeout: 20_000 });
  await orderCard.getByTestId('pickup-code-input').fill(orderDetail.deliveryCode);
  await orderCard.getByTestId('confirm-pickup-btn').click();
  await expect(orderCard).not.toBeVisible({ timeout: 20_000 });

  // 3) Consumidora abre /pedidos/[id], solicita direito de arrependimento -> aprovação automática -> sinaliza devolução.
  const consumerCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const consumer = await consumerCtx.newPage();
  await signInUi(consumer, `${WEB}/entrar?next=${encodeURIComponent(`/pedidos/${orderId}`)}`, '11900000014');
  await expect(consumer).toHaveURL(new RegExp(`/pedidos/${orderId}`), { timeout: 60_000 });
  await expect(consumer.getByTestId('web-order-status')).toContainText('Entregue', { timeout: 20_000 });

  await expect(consumer.getByTestId('web-return-form')).toBeVisible({ timeout: 20_000 });
  await consumer.getByTestId('web-submit-return').click();
  await expect(consumer.getByTestId('web-return-status')).toContainText('Devolução aprovada', { timeout: 20_000 });
  await consumer.getByTestId('web-mark-returned').click();
  await expect(consumer.getByTestId('web-return-status')).toContainText('Item devolvido pelo cliente', { timeout: 20_000 });

  // 4) José abre a aba "Devoluções" no Portal e confirma o recebimento e reembolso.
  await portal.getByRole('tab', { name: 'Devoluções' }).click();
  await expect(portal.getByTestId('seller-returns-tab')).toBeVisible({ timeout: 20_000 });
  const returnCard = portal.getByTestId('seller-return-card').filter({ hasText: `#${orderNumber}` }).first();
  await expect(returnCard).toBeVisible({ timeout: 20_000 });
  await returnCard.getByTestId('seller-confirm-return-receipt').click();
  await expect(returnCard.getByTestId('seller-return-status')).toContainText('Reembolsado', { timeout: 20_000 });

  // 5) Consumidora vê status "Reembolsado" e confirmação de reembolso em /pedidos/[id].
  await expect(consumer.getByTestId('web-return-status')).toContainText('Reembolsado', { timeout: 20_000 });
  await expect(consumer.getByTestId('web-return-refunded')).toBeVisible({ timeout: 15_000 });

  await portalCtx.close();
  await consumerCtx.close();
});
