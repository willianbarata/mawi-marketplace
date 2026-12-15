import { expect, test, type Page } from '@playwright/test';

/**
 * SPEC-RT-001 nas telas:
 * 1) Tempo real (SignalR): pedido novo aparece no Portal (com status "Ao vivo") e o aceite volta ao App MAWI
 *    em menos de 4 s (sem esperar o polling de 10 s).
 * 2) CA-RT-07: com o hub `/hubs/market` bloqueado, a tela da loja não exibe erro e continua atualizando por polling.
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

async function placePizzaOrder(app: Page): Promise<string> {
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
  return title!.match(/Pedido #(\d+)/)![1];
}

test('tempo-real: pedido chega ao Portal ao vivo e aceite volta ao App sem esperar polling', async ({ browser }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Conta demo compartilhada entre projetos');

  const portal = await (await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } })).newPage();
  await signInPortal(portal, '11900000011'); // Marina, dona
  await portal.getByRole('tab', { name: 'Pedidos' }).click();
  await expect(portal.getByTestId('realtime-status')).toContainText('Ao vivo', { timeout: 15_000 });

  const app = await (await browser.newContext({ locale: 'pt-BR' })).newPage();
  await signInApp(app, '11900000014'); // Ana, cliente

  const number = await placePizzaOrder(app);

  // Chega ao Portal via SignalR em < 4 s (sem esperar o polling de 10 s / 60 s).
  const card = portal.getByTestId('seller-order').filter({ hasText: `Pedido #${number}` });
  await expect(card).toBeVisible({ timeout: 4_000 });

  await card.getByRole('button', { name: 'Aceitar' }).click();
  await expect(card.getByText('Aceito', { exact: true })).toBeVisible();

  // Aceite chega ao App MAWI via SignalR em < 4 s.
  await expect(app.getByText('Aceito').locator('visible=true').first()).toBeVisible({ timeout: 4_000 });

  // Limpa cancelando o pedido de teste para não poluir a fila.
  await card.getByRole('button', { name: 'Cancelar pedido' }).click();
});

test('CA-RT-07: hub fora do ar mantem a tela da loja atualizando por polling sem erro', async ({ browser }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Conta demo compartilhada entre projetos');

  const portalContext = await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } });
  const portal = await portalContext.newPage();
  await portal.route('**/hubs/market**', (route) => route.abort('failed'));

  await signInPortal(portal, '11900000011');
  await portal.getByRole('tab', { name: 'Pedidos' }).click();
  await expect(portal.getByTestId('realtime-status')).toContainText('Atualizando automaticamente');

  const app = await (await browser.newContext({ locale: 'pt-BR' })).newPage();
  await signInApp(app, '11900000014');
  const number = await placePizzaOrder(app);

  // Sem hub, o polling de reserva (10 s) traz o pedido novo sem exibir erro ao usuário.
  const card = portal.getByTestId('seller-order').filter({ hasText: `Pedido #${number}` });
  await expect(card).toBeVisible({ timeout: 15_000 });
  await expect(portal.getByRole('alert').filter({ hasText: /erro/i })).toHaveCount(0);

  await card.getByRole('button', { name: 'Recusar' }).click();
});
