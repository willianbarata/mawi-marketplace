import { expect, test, type Page } from '@playwright/test';

/**
 * SPEC-FIN-001 (fluxo completo do Financeiro da loja):
 * Pedido Pix confirmado → Marina vê extrato e baixa CSV na aba Financeiro do Portal →
 * Olívia no Backoffice confere conciliação, emite NFS-e do mês e lança ajuste > R$ 50,00 (aguardando 2º operador) →
 * Helena (2ª operadora) aprova o ajuste → Marina vê ajuste e NFS-e no Portal.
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
    body: JSON.stringify({ phone, code, app, deviceId: `e2e-fin-${phone}`, deviceName: 'E2E', platform: 'web' }),
  });
  return (await resp.json()) as { accessToken: string; accountId: string };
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

test('financeiro: extrato da loja, CSV, conciliacao, NFSe e dupla alcada em ajuste', async ({ browser }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Conta demo compartilhada entre projetos');

  // Garante a loja aberta e cria um pedido Pix pago para alimentar o livro-razão via Outbox.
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

  const settleResp = await fetch(`${API}/api/v1/dev/payments/${payment.id}/pay`, { method: 'POST' });
  expect(settleResp.ok, await settleResp.text()).toBeTruthy();

  // Portal do Parceiro: Marina vê o extrato na aba Financeiro e baixa o CSV.
  const portal = await (await browser.newContext({ locale: 'pt-BR', acceptDownloads: true, viewport: { width: 1280, height: 900 } })).newPage();
  await signInWeb(portal, 'http://localhost:3101/', '11900000011');
  await portal.getByRole('tab', { name: 'Financeiro' }).click();
  await expect(portal.getByTestId('finance-summary')).toBeVisible({ timeout: 20_000 });
  await expect(portal.getByTestId('finance-entry').filter({ hasText: `#${placed.number}` }).first()).toBeVisible({ timeout: 15_000 });

  const downloadPromise = portal.waitForEvent('download');
  await portal.getByTestId('download-finance-csv').click();
  const download = await downloadPromise;
  expect(download.suggestedFilename()).toMatch(/^extrato-mawi-\d{4}-\d{2}\.csv$/);

  // Backoffice (Olívia): confere conciliação, emite NFS-e e lança ajuste acima de R$ 50,00.
  const bo1 = await (await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } })).newPage();
  await signInWeb(bo1, 'http://localhost:3102/', '11900000001');
  await bo1.getByRole('tab', { name: 'Financeiro' }).click();
  await expect(bo1.getByTestId('admin-finance')).toBeVisible();

  await bo1.getByLabel('Id da loja').fill(SELLER_ID);
  await bo1.getByTestId('reconcile-btn').click();
  await expect(bo1.getByTestId('admin-finance-feedback')).toHaveText(/Conciliação fechada|delta líquido R\$\s*0,00/);

  await bo1.getByTestId('issue-invoice-btn').click();
  await expect(bo1.getByTestId('admin-finance-feedback')).toContainText('NFS-e emitida: SIM-');

  const reason = `Bonificacao piloto ${Date.now()}`;
  await bo1.getByLabel('Valor (R$)').fill('75,00');
  await bo1.getByLabel('Motivo obrigatório').fill(reason);
  await bo1.getByTestId('request-adjustment-btn').click();
  await expect(bo1.getByTestId('admin-finance-feedback')).toContainText('Aguardando 2º operador');

  // Backoffice (Helena, 2ª operadora financeira): aprova o ajuste pendente.
  const bo2 = await (await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } })).newPage();
  await signInWeb(bo2, 'http://localhost:3102/', '11900000003');
  await bo2.getByRole('tab', { name: 'Financeiro' }).click();
  const pendingCard = bo2.getByTestId('admin-adjustment').filter({ hasText: reason });
  await expect(pendingCard).toBeVisible();
  await pendingCard.getByRole('button', { name: 'Aprovar' }).click();
  await expect(bo2.getByTestId('admin-finance-feedback')).toContainText('Aprovado');

  // Marina recarrega o Portal e vê o ajuste aprovado e a NFS-e emitida.
  await portal.reload();
  await portal.getByRole('tab', { name: 'Financeiro' }).click();
  await expect(portal.getByTestId('month-invoice-alert')).toContainText('SIM-');
  await expect(portal.getByTestId('finance-entry').filter({ hasText: reason })).toBeVisible();
});
