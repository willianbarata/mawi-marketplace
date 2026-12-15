import { expect, test, type Page } from '@playwright/test';

/**
 * SPEC-REV-001 (fluxo 3 completo com avaliação):
 * Ana pede no App MAWI → Marina aceita, marca pronto e atribui Bruno → Bruno sai e entrega →
 * Ana avalia a loja no App MAWI → avaliação aparece na página da loja e na aba Avaliações do Portal →
 * Marina responde publicamente.
 */

const API = 'http://localhost:5180';
const SELLER_ID = '01938c4e-0000-7000-8000-00005e11e001';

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
    body: JSON.stringify({ phone, code, app, deviceId: `e2e-rev-${phone}`, deviceName: 'E2E', platform: 'web' }),
  });
  return (await resp.json()) as { accessToken: string; accountId: string };
}

async function signInApp(page: Page, phone: string) {
  await page.goto('http://localhost:8082/login');
  await page.evaluate(() => localStorage.clear());
  await page.goto('http://localhost:8082/login');
  await page.getByTestId('phone').fill(phone);
  await page.getByTestId('send-code').click();
  const hint = page.getByText(/Ambiente de desenvolvimento — código: \d{6}/).locator('visible=true');
  await expect(hint).toBeVisible({ timeout: 60_000 });
  const code = (await hint.textContent())!.match(/\d{6}/)![0];
  await page.getByTestId('code').fill(code);
  await page.getByTestId('confirm').click();
  await expect(page.getByTestId('my-orders')).toBeVisible();
}

async function signInPortal(page: Page, phone: string) {
  await page.goto('http://localhost:3101/');
  await page.evaluate(() => localStorage.clear());
  await page.goto('http://localhost:3101/');
  await page.getByLabel('Celular com DDD').fill(phone);
  await page.getByRole('button', { name: 'Receber código' }).click();
  const hint = page.getByText(/Ambiente de desenvolvimento — código: \d{6}/);
  await expect(hint).toBeVisible();
  const code = (await hint.textContent())!.match(/\d{6}/)![0];
  await page.getByLabel('Código').fill(code);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
}

test('avaliacao: pedido entregue, cliente avalia, aparece na loja e loja responde', async ({ browser }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Conta demo compartilhada entre projetos');

  // Garante a loja aberta (caso alguma rodada anterior tenha disparado pausa automática).
  const marina = await apiLogin('11900000011', 'partner');
  const sellerHeaders = { 'Content-Type': 'application/json', Authorization: `Bearer ${marina.accessToken}`, 'X-Seller-Id': SELLER_ID };
  await fetch(`${API}/api/v1/seller/resume`, { method: 'POST', headers: { ...sellerHeaders, 'Idempotency-Key': crypto.randomUUID() }, body: '{}' });

  const app = await (await browser.newContext({ locale: 'pt-BR' })).newPage();
  await signInApp(app, '11900000014'); // Ana

  await app.goto('http://localhost:8082/store/pizzaria-forno-da-praca-11e001');
  await expect(app.getByText('Aberta').locator('visible=true').first()).toBeVisible({ timeout: 60_000 });
  const calabresa = app.getByTestId(/^menu-item-/).filter({ hasText: 'Calabresa' }).locator('visible=true').first();
  await calabresa.getByTestId(/^add-/).click();
  await calabresa.getByTestId('confirm-add').click();
  const replace = app.getByTestId('replace-cart').locator('visible=true');
  if (await replace.isVisible().catch(() => false)) await replace.click();
  await app.getByTestId('view-cart').locator('visible=true').click();

  await expect(app.getByTestId('cart-line').locator('visible=true').first()).toContainText('Calabresa');
  await app.getByTestId('method-cash_on_delivery').locator('visible=true').click();
  await app.getByTestId('place-order').locator('visible=true').click();
  await expect(app.getByText('Aguardando aceite').locator('visible=true')).toBeVisible();

  const orderId = app.url().split('/order/')[1]!.split('?')[0]!;

  // Avança o pedido até "Entregue" (Marina aceita/pronto/atribui Bruno; Bruno sai e confirma).
  const bruno = await apiLogin('11900000015', 'courier');
  const ana = await apiLogin('11900000014', 'consumer');
  const courierHeaders = { 'Content-Type': 'application/json', Authorization: `Bearer ${bruno.accessToken}`, 'X-Seller-Id': SELLER_ID };

  await fetch(`${API}/api/v1/seller/orders/${orderId}/accept`, { method: 'POST', headers: { ...sellerHeaders, 'Idempotency-Key': crypto.randomUUID() }, body: '{}' });
  await fetch(`${API}/api/v1/seller/orders/${orderId}/ready`, { method: 'POST', headers: { ...sellerHeaders, 'Idempotency-Key': crypto.randomUUID() } });
  const delivery = (await (
    await fetch(`${API}/api/v1/seller/orders/${orderId}/courier`, {
      method: 'POST',
      headers: { ...sellerHeaders, 'Idempotency-Key': crypto.randomUUID() },
      body: JSON.stringify({ courierAccountId: bruno.accountId }),
    })
  ).json()) as { id: string };
  await fetch(`${API}/api/v1/courier/deliveries/${delivery.id}/start`, { method: 'POST', headers: { ...courierHeaders, 'Idempotency-Key': crypto.randomUUID() }, body: '{}' });
  const orderDetail = (await (await fetch(`${API}/api/v1/me/orders/${orderId}`, { headers: { Authorization: `Bearer ${ana.accessToken}` } })).json()) as { deliveryCode?: string };
  await fetch(`${API}/api/v1/courier/deliveries/${delivery.id}/confirm`, {
    method: 'POST',
    headers: { ...courierHeaders, 'Idempotency-Key': crypto.randomUUID() },
    body: JSON.stringify({ code: orderDetail.deliveryCode ?? null }),
  });

  // App MAWI recebe "Entregue" em tempo real e exibe o card "Como foi?".
  await expect(app.getByTestId('review-card').locator('visible=true')).toBeVisible({ timeout: 15_000 });
  const tag = Array.from({ length: 6 }, () => 'abcdefghjkmnpqrstuvwxyz'[Math.floor(Math.random() * 23)]).join('');
  const comment = `Pizza impecavel ${tag}`;
  await app.getByTestId('store-star-5').locator('visible=true').click();
  await app.getByTestId('tag-chegou_quente').locator('visible=true').click();
  await app.getByTestId('store-review-comment').locator('visible=true').fill(comment);
  await app.getByTestId('submit-store-review').locator('visible=true').click();
  await expect(app.getByTestId('store-review-status').locator('visible=true')).toContainText('Avaliação enviada');

  // Página da loja no App MAWI exibe a nota/status e o comentário da Ana.
  await app.goto('http://localhost:8082/store/pizzaria-forno-da-praca-11e001');
  await expect(app.getByTestId('store-rating').locator('visible=true')).toBeVisible({ timeout: 15_000 });
  await expect(app.getByTestId('store-reviews').locator('visible=true')).toContainText(comment);

  // Portal do Parceiro: Marina vê a avaliação na aba Avaliações e responde publicamente.
  const portal = await (await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } })).newPage();
  await signInPortal(portal, '11900000011');
  await portal.getByRole('tab', { name: 'Avaliações' }).click();
  const reviewCard = portal.getByTestId('seller-review').filter({ hasText: comment });
  await expect(reviewCard).toBeVisible();
  await reviewCard.getByLabel('Escreva uma resposta pública (uma por avaliação)…').fill('Muito obrigado, Ana!');
  await reviewCard.getByRole('button', { name: 'Responder' }).click();
  await expect(reviewCard).toContainText('Muito obrigado, Ana!');
});
