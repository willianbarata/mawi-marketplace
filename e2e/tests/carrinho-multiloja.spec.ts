import { expect, test, type Page } from '@playwright/test';

/**
 * SPEC-MKT-001 (E2E fluxo 6 — docs/60 §2):
 * - Consumidora (Ana) monta carrinho multi-loja com 2 lojas (Pizzaria Forno da Praça + Bazar Central).
 * - Escolhe Entrega para a Pizzaria e Retirada na loja para o Bazar Central em /sacola-lojas.
 * - Fecha compra única (1 pedido-pai -> 2 subpedidos) e paga Pix único em /checkouts/[id].
 * - No Portal: Marina (Pizzaria) recusa seu subpedido; José (Bazar Central) vê o selo "Retirada na loja" e aceita.
 * - Consumidora confirma em /checkouts/[id] o estorno parcial apenas da Pizzaria e o subpedido aceito do Bazar com código de retirada.
 */

const API = 'http://localhost:5180';
const WEB = 'http://localhost:3100';
const PORTAL = 'http://localhost:3101';

const PIZZARIA_ID = '01938c4e-0000-7000-8000-00005e11e001';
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
    body: JSON.stringify({ phone, code, app, deviceId: `e2e-mkt-${phone}`, deviceName: 'E2E', platform: 'web' }),
  });
  return (await resp.json()) as { accessToken: string };
}

async function ensureStoreOpen(phone: string, sellerId: string) {
  const { accessToken } = await apiLogin(phone, 'partner');
  const headers = {
    'Content-Type': 'application/json',
    Authorization: `Bearer ${accessToken}`,
    'X-Seller-Id': sellerId,
    'Idempotency-Key': crypto.randomUUID(),
  };
  await fetch(`${API}/api/v1/seller/resume`, { method: 'POST', headers, body: '{}' });
  await fetch(`${API}/api/v1/seller/reopen`, { method: 'POST', headers, body: '{}' });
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

test('Fluxo 6 (SPEC-MKT-001): carrinho multi-loja, Pix único, recusa parcial e retirada na loja', async ({ browser }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Contas demo compartilhadas entre projetos');
  test.setTimeout(240_000);

  // 1) Garante as duas lojas abertas e busca seus produtos de varejo publicados.
  await ensureStoreOpen('11900000011', PIZZARIA_ID);
  await ensureStoreOpen('11900000013', BAZAR_ID);

  const sellers = (await (await fetch(`${API}/api/v1/public/sellers`)).json()) as Array<{ slug: string; tradeName: string }>;
  const pizzaria = sellers.find((s) => s.tradeName.includes('Pizzaria Forno da Praça'))!;
  const bazar = sellers.find((s) => s.tradeName.includes('Bazar Central'))!;
  expect(pizzaria).toBeTruthy();
  expect(bazar).toBeTruthy();

  const pizzariaCatalog = (await (await fetch(`${API}/api/v1/public/sellers/${pizzaria.slug}/products`)).json()) as {
    products: Array<{ id: string; name: string; variants: Array<{ id: string; availableStock: number }> }>;
  };
  const bazarCatalog = (await (await fetch(`${API}/api/v1/public/sellers/${bazar.slug}/products`)).json()) as {
    products: Array<{ id: string; name: string; variants: Array<{ id: string; availableStock: number }> }>;
  };

  const avental = pizzariaCatalog.products.find((p) => p.name.includes('Avental')) ?? pizzariaCatalog.products[0];
  const garrafa = bazarCatalog.products.find((p) => p.name.includes('Garrafa')) ?? bazarCatalog.products[0];
  expect(avental).toBeTruthy();
  expect(garrafa).toBeTruthy();

  // Monta carrinho multi-loja para Ana (11900000014) com 1 produto de cada loja.
  const ana = await apiLogin('11900000014', 'consumer');
  const anaHeaders = { 'Content-Type': 'application/json', Authorization: `Bearer ${ana.accessToken}` };
  await fetch(`${API}/api/v1/me/market/cart`, { method: 'DELETE', headers: anaHeaders });
  const putA = await fetch(`${API}/api/v1/me/market/cart/lines`, {
    method: 'PUT',
    headers: anaHeaders,
    body: JSON.stringify({ productId: avental.id, variantId: avental.variants[0].id, quantity: 1 }),
  });
  expect(putA.status).toBe(200);
  const putB = await fetch(`${API}/api/v1/me/market/cart/lines`, {
    method: 'PUT',
    headers: anaHeaders,
    body: JSON.stringify({ productId: garrafa.id, variantId: garrafa.variants[0].id, quantity: 1 }),
  });
  expect(putB.status).toBe(200);

  // 2) Consumidora entra no site, revisa /sacola-lojas, escolhe Retirada na loja no Bazar e fecha compra.
  const consumerCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const consumer = await consumerCtx.newPage();
  await signInUi(consumer, `${WEB}/entrar?next=${encodeURIComponent('/sacola-lojas')}`, '11900000014');
  await expect(consumer).toHaveURL(/\/sacola-lojas/, { timeout: 60_000 });

  await expect(consumer.getByTestId('market-cart-summary')).toContainText('2 lojas', { timeout: 20_000 });
  await expect(consumer.getByTestId('market-cart-group')).toHaveCount(2);

  // Alterna Bazar Central para Retirada na loja -> frete grátis nessa loja.
  await consumer.getByTestId(`fulfillment-${BAZAR_ID}-pickup`).click();
  await expect(consumer.getByTestId('market-cart-group').filter({ hasText: 'Bazar Central' })).toContainText('Retirada grátis', { timeout: 15_000 });

  // Fecha compra com Pix único -> vai para /checkouts/[id].
  await consumer.getByTestId('market-method-pix').click();
  await expect(consumer.getByTestId('market-place-checkout')).toBeEnabled({ timeout: 15_000 });
  await consumer.getByTestId('market-place-checkout').click();
  await expect(consumer).toHaveURL(/\/checkouts\/[0-9a-f-]+/, { timeout: 60_000 });

  // 3) Gera e simula o pagamento Pix único.
  await consumer.getByTestId('checkout-start-pix').click();
  await expect(consumer.getByTestId('checkout-pix-code')).toBeVisible({ timeout: 15_000 });
  await consumer.getByTestId('checkout-simulate-pix').click();
  await expect(consumer.getByTestId('checkout-payment-status')).toContainText('Pago', { timeout: 20_000 });
  await expect(consumer.getByTestId('checkout-suborder')).toHaveCount(2);

  // 4) Marina (Pizzaria Forno da Praça) recusa seu subpedido no Portal.
  const marinaCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const marinaPage = await marinaCtx.newPage();
  await signInUi(marinaPage, PORTAL, '11900000011');
  const pizzariaOrder = marinaPage.getByTestId('seller-order').filter({ hasText: avental.name }).first();
  await expect(pizzariaOrder).toBeVisible({ timeout: 30_000 });
  await pizzariaOrder.getByLabel('Motivo').fill('Última peça avariada no estoque');
  await pizzariaOrder.getByRole('button', { name: 'Recusar' }).click();
  await expect(pizzariaOrder).not.toBeVisible({ timeout: 20_000 });

  // 5) José (Bazar Central) vê o selo "Retirada na loja" e aceita seu subpedido no Portal.
  const joseCtx = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const josePage = await joseCtx.newPage();
  await signInUi(josePage, PORTAL, '11900000013');
  const storeSelect = josePage.getByRole('combobox', { name: /Loja/ });
  await expect(storeSelect).toBeVisible({ timeout: 25_000 });
  if (!(await storeSelect.textContent())?.includes('Bazar Central')) {
    await storeSelect.click();
    await josePage.getByRole('option', { name: /Bazar Central/ }).click();
  }
  const bazarOrder = josePage.getByTestId('seller-order').filter({ hasText: garrafa.name }).first();
  await expect(bazarOrder).toBeVisible({ timeout: 30_000 });
  await expect(bazarOrder.getByTestId('order-pickup-badge')).toContainText('Retirada na loja');
  await bazarOrder.getByRole('button', { name: 'Aceitar' }).click();
  await expect(bazarOrder).toContainText('Aceito', { timeout: 20_000 });

  // 6) Consumidora confere em /checkouts/[id] o estorno parcial da Pizzaria e o pedido aceito do Bazar.
  await expect(consumer.getByTestId('checkout-payment-status')).toContainText('Estornado parcialmente', { timeout: 20_000 });
  await expect(consumer.getByTestId('checkout-partial-refund-alert')).toBeVisible({ timeout: 15_000 });

  const pizzariaSuborder = consumer.getByTestId('checkout-suborder').filter({ hasText: 'Pizzaria Forno da Praça' }).first();
  await expect(pizzariaSuborder.getByTestId('checkout-suborder-status')).toContainText('Recusado');
  await expect(pizzariaSuborder.getByTestId('checkout-suborder-refund')).toContainText('Estornado:');

  const bazarSuborder = consumer.getByTestId('checkout-suborder').filter({ hasText: 'Bazar Central' }).first();
  await expect(bazarSuborder.getByTestId('checkout-suborder-status')).toContainText('Aceito');
  await expect(bazarSuborder).toContainText('Código de retirada:');

  await consumerCtx.close();
  await marinaCtx.close();
  await joseCtx.close();
});
