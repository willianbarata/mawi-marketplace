import { expect, test, type Page } from '@playwright/test';

/**
 * SPEC-SUP-001 (fluxo completo de suporte + reembolso parcial refletido no Financeiro):
 * Pedido Pix confirmado → Ana abre chamado no App MAWI → Marina responde na aba Suporte do Portal →
 * Olívia no Backoffice grava nota interna e aprova reembolso parcial pelo chamado →
 * estorno aparece no extrato da aba Financeiro do Portal (Etapa 3) e a nota interna não vaza para a loja.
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
    body: JSON.stringify({ phone, code, app, deviceId: `e2e-sup-${phone}`, deviceName: 'E2E', platform: 'web' }),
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

test('suporte: cliente abre chamado, loja responde, backoffice estorna parcial e aparece no extrato', async ({ browser }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Conta demo compartilhada entre projetos');

  // Setup: garante loja aberta e cria pedido Pix pago da Ana.
  const marina = await apiLogin('11900000011', 'partner');
  const sellerHeaders = { 'Content-Type': 'application/json', Authorization: `Bearer ${marina.accessToken}`, 'X-Seller-Id': SELLER_ID };
  await fetch(`${API}/api/v1/seller/resume`, { method: 'POST', headers: { ...sellerHeaders, 'Idempotency-Key': crypto.randomUUID() }, body: '{}' });

  const ana = await apiLogin('11900000014', 'consumer');
  const anaHeaders = { 'Content-Type': 'application/json', Authorization: `Bearer ${ana.accessToken}` };
  const menu = (await (await fetch(`${API}/api/v1/public/sellers/pizzaria-forno-da-praca-11e001/menu`)).json()) as {
    sections: { items: { id: string; name: string; sizes?: { id: string }[] }[] }[];
  };
  const item = menu.sections.flatMap((s) => s.items).find((i) => i.name.includes('Calabresa'))!;
  const addresses = (await (await fetch(`${API}/api/v1/me/addresses`, { headers: anaHeaders })).json()) as { id: string }[];

  const cartResp = await fetch(`${API}/api/v1/me/cart/lines`, {
    method: 'PUT',
    headers: anaHeaders,
    body: JSON.stringify({ itemId: item.id, sizeId: item.sizes?.[0]?.id ?? null, quantity: 1, optionIds: [], replaceCart: true }),
  });
  expect(cartResp.ok, await cartResp.text()).toBeTruthy();

  const orderResp = await fetch(`${API}/api/v1/me/orders`, {
    method: 'POST',
    headers: { ...anaHeaders, 'Idempotency-Key': crypto.randomUUID() },
    body: JSON.stringify({ addressId: addresses[0]!.id, paymentMethod: 'pix' }),
  });
  expect(orderResp.ok, await orderResp.clone().text()).toBeTruthy();
  const placed = (await orderResp.json()) as { id: string; number: number };

  const payResp = await fetch(`${API}/api/v1/me/orders/${placed.id}/payment`, {
    method: 'POST',
    headers: { ...anaHeaders, 'Idempotency-Key': crypto.randomUUID() },
    body: '{}',
  });
  expect(payResp.ok, await payResp.clone().text()).toBeTruthy();
  const payment = (await payResp.json()) as { id: string };
  expect((await fetch(`${API}/api/v1/dev/payments/${payment.id}/pay`, { method: 'POST' })).ok).toBeTruthy();

  // 1) Ana abre chamado no App MAWI na tela do pedido.
  const app = await (await browser.newContext({ locale: 'pt-BR' })).newPage();
  await signInApp(app, '11900000014');
  await app.goto(`http://localhost:8082/order/${placed.id}`);
  await expect(app.getByTestId('support-card').locator('visible=true')).toBeVisible({ timeout: 20_000 });
  await app.getByTestId('open-support-ticket').locator('visible=true').click();
  await app.getByTestId('support-reason-item_missing').locator('visible=true').click();
  const desc = `Faltou a borda do pedido ${placed.number}`;
  await app.getByTestId('support-description').locator('visible=true').fill(desc);
  await app.getByTestId('support-disputed').locator('visible=true').fill('15,00');
  await app.getByTestId('submit-support-ticket').locator('visible=true').click();
  await expect(app.getByTestId('support-status').locator('visible=true')).toContainText('Chamado aberto');

  // 2) Marina vê o chamado na aba Suporte do Portal do Parceiro e responde.
  const portal = await (await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } })).newPage();
  await signInWeb(portal, 'http://localhost:3101/', '11900000011');
  await portal.getByRole('tab', { name: 'Suporte' }).click();
  const sellerTicketItem = portal.getByTestId('seller-support-item').filter({ hasText: `#${placed.number}` });
  await expect(sellerTicketItem).toBeVisible({ timeout: 15_000 });
  await sellerTicketItem.click();
  const detail = portal.getByTestId('seller-support-detail');
  await expect(detail).toContainText(desc);
  await detail.getByLabel('Escreva uma mensagem…').fill('Confirmamos a falta da borda, pode estornar R$ 15,00.');
  await detail.getByRole('button', { name: 'Enviar' }).click();
  await expect(detail).toContainText('Confirmamos a falta da borda');

  // 3) Olívia no Backoffice grava nota interna e aprova reembolso parcial de R$ 15,00.
  const bo = await (await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } })).newPage();
  await signInWeb(bo, 'http://localhost:3102/', '11900000001');
  await bo.getByRole('tab', { name: 'Suporte' }).click();
  const adminTicketItem = bo.getByTestId('admin-support-item').filter({ hasText: `#${placed.number}` });
  await expect(adminTicketItem).toBeVisible({ timeout: 15_000 });
  await adminTicketItem.click();

  const adminDetail = bo.getByTestId('admin-support-detail');
  const secretNote = `SIGILO_INTERNO_${placed.number}`;
  await adminDetail.getByLabel('Escreva uma mensagem…').fill(secretNote);
  await adminDetail.getByLabel('Nota interna (só Backoffice)').check();
  await bo.getByTestId('admin-send-message').click();
  await expect(adminDetail).toContainText(secretNote);

  const refundReason = `Borda faltante pedido ${placed.number}`;
  await adminDetail.getByLabel('Valor do reembolso (R$)').fill('15,00');
  await adminDetail.getByLabel('Motivo obrigatório do reembolso').fill(refundReason);
  await bo.getByTestId('admin-refund-ticket-btn').click();
  await expect(bo.getByTestId('admin-support-feedback')).toContainText('Reembolso de R$');

  // 4) No Portal do Parceiro: nota interna NÃO vaza para a loja, e o estorno aparece na aba Financeiro!
  await portal.reload();
  await portal.getByRole('tab', { name: 'Suporte' }).click();
  await portal.getByTestId('seller-support-item').filter({ hasText: `#${placed.number}` }).click();
  await expect(portal.getByTestId('seller-support-detail')).toContainText('Reembolsado: R$');
  await expect(portal.getByTestId('seller-support-detail')).not.toContainText(secretNote);

  await portal.getByRole('tab', { name: 'Financeiro' }).click();
  await expect(portal.getByTestId('finance-entry').filter({ hasText: refundReason }).first()).toBeVisible({ timeout: 15_000 });
});
