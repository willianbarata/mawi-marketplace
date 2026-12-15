import { expect, test, type Page } from '@playwright/test';

/**
 * SPEC-ORD-001 + SPEC-SEL-002 + SPEC-DLV-001 nas telas: a Ana pede no App MAWI, a Marina aceita no Portal do Parceiro,
 * marca pronto e atribui o Bruno (entregador da pizzaria). Usa a mesma conta da Ana: roda só no projeto desktop.
 */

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

test('pedido-delivery: cliente pede, loja aceita, marca pronto e atribui o entregador', async ({ browser }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Conta da Ana compartilhada entre projetos');

  const app = await (await browser.newContext({ locale: 'pt-BR' })).newPage();
  await signInApp(app, '11900000014'); // Ana, cliente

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
  const title = await app.getByText(/Pedido #\d+/).locator('visible=true').first().textContent();
  const number = title!.match(/Pedido #(\d+)/)![1];

  const portal = await (await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } })).newPage();
  await signInPortal(portal, '11900000011'); // Marina, dona
  await portal.getByRole('tab', { name: 'Pedidos' }).click();
  await expect(portal.getByTestId('store-state')).toContainText('Aberta');
  const card = portal.getByTestId('seller-order').filter({ hasText: `Pedido #${number}` });
  await expect(card).toBeVisible();
  await card.getByRole('button', { name: 'Aceitar' }).click();
  await expect(card.getByText('Aceito', { exact: true })).toBeVisible();
  await card.getByRole('button', { name: 'Pronto' }).click();
  await expect(card.getByText('Pronto', { exact: true })).toBeVisible();
  await card.getByRole('combobox', { name: 'Entregador' }).click();
  await portal.getByRole('option', { name: /Bruno/ }).click();
  await expect(card.getByRole('combobox', { name: 'Entregador' })).toContainText('Bruno');

  await expect(app.getByText('Pronto').locator('visible=true').first()).toBeVisible({ timeout: 20_000 });
});

test('pausa-da-loja: dono pausa 15 min e retoma', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Altera o estado da loja demo');
  await signInPortal(page, '11900000013'); // José: lanchonete (a pizzaria fica aberta para o outro teste)
  await page.getByRole('tab', { name: 'Horários' }).click();
  await expect(page.getByTestId('store-state')).toBeVisible();
  if ((await page.getByTestId('store-state').textContent())?.includes('Pausada')) {
    await page.getByRole('button', { name: 'Retomar' }).click();
  }
  await page.getByRole('button', { name: 'Pausar 15 min' }).click();
  await expect(page.getByTestId('store-state')).toContainText('Pausada até');
  await page.getByRole('button', { name: 'Retomar' }).click();
  await expect(page.getByTestId('store-state')).toContainText('Aberta');
});
