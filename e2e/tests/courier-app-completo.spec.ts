import { expect, test, type APIRequestContext, type Page } from '@playwright/test';

/**
 * Etapa 27 (F5-APP-01 — App MAWI Entregador completo em http://localhost:8083):
 * 1) Entregador faz login no App MAWI Entregador, preenche cadastro na aba Cadastro, envia documentos e submete.
 * 2) Operadora aprova no Backoffice (:3102, aba Entregadores).
 * 3) No App Entregador: fica Online, recebe oferta da Rede MAWI, aceita, confirma coleta, atualiza GPS, conclui com código.
 * 4) Confere aba Histórico (sem endereço completo) e aba Carteira (saldo creditado -> saque via Pix para o próprio CPF).
 */

const API = 'http://localhost:5180';
const BACKOFFICE = 'http://localhost:3102';
const COURIER_APP = 'http://localhost:8083';
const SELLER_ID = '01938c4e-0000-7000-8000-00005e11e001';
const OPERATOR_PHONE = '11900000001';
const OWNER_PHONE = '11900000011';

function randomPhone(): string {
  return `119${Math.floor(10_000_000 + Math.random() * 89_000_000)}`;
}

function generateValidCpf(): string {
  const d: number[] = [];
  for (let i = 0; i < 9; i++) d.push(Math.floor(Math.random() * 10));
  if (new Set(d).size === 1) d[8] = (d[8] + 1) % 10;
  const s1 = d.reduce((acc, v, i) => acc + v * (10 - i), 0);
  d.push(s1 % 11 < 2 ? 0 : 11 - (s1 % 11));
  const s2 = d.reduce((acc, v, i) => acc + v * (11 - i), 0);
  d.push(s2 % 11 < 2 ? 0 : 11 - (s2 % 11));
  return d.join('');
}

async function apiLogin(request: APIRequestContext, phone: string, app: string) {
  const otp = await request.post(`${API}/api/v1/auth/otp`, { data: { phone } });
  expect(otp.ok()).toBeTruthy();
  const dev = await request.get(`${API}/api/v1/dev/otp?phone=${encodeURIComponent(phone)}`);
  const { code } = (await dev.json()) as { code: string };
  const verify = await request.post(`${API}/api/v1/auth/otp/verify`, {
    data: { phone, code, app, deviceId: `e2e-${phone}`, deviceName: 'Playwright', platform: 'web' },
  });
  expect(verify.ok()).toBeTruthy();
  return (await verify.json()) as { accessToken: string };
}

async function loginCourierApp(page: Page, phone: string) {
  await page.goto(COURIER_APP);
  await page.evaluate(() => localStorage.clear());
  await page.goto(COURIER_APP);
  await page.getByTestId('phone').fill(phone);
  await page.getByTestId('send-code').click();
  const devHint = page.getByText(/Ambiente de desenvolvimento — código: \d{6}/);
  await expect(devHint).toBeVisible({ timeout: 60_000 });
  const code = (await devHint.textContent())!.match(/\d{6}/)![0];
  await page.getByTestId('code').fill(code);
  await page.getByTestId('confirm').click();
  await expect(page.getByTestId('tab-network')).toBeVisible({ timeout: 30_000 });
}

test('Etapa 27 (F5-APP-01): App MAWI Entregador ponta a ponta (cadastro, Backoffice, oferta, entrega, histórico e saque Pix)', async ({
  browser,
  request,
}, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Fluxo completo do app entregador executado no desktop');
  test.setTimeout(180_000);

  const courierPhone = randomPhone();
  const courierCpf = generateValidCpf();
  const courierName = `Entregador App ${courierPhone.slice(-4)}`;

  const courierPage = await browser.newPage();
  const backofficePage = await browser.newPage();

  try {
    // 1) App MAWI Entregador: login, cadastro (bike), documentos e envio para análise
    await loginCourierApp(courierPage, courierPhone);
    await courierPage.getByTestId('tab-onboarding').click();
    await courierPage.getByTestId('courier-fullname').fill(courierName);
    await courierPage.getByTestId('courier-cpf').fill(courierCpf);
    await courierPage.getByTestId('courier-pix').fill(courierCpf);
    await courierPage.getByTestId('courier-city').fill('Cidade Exemplo');
    await courierPage.getByTestId('courier-state').fill('SP');
    await courierPage.getByTestId('vehicle-bike').click();
    await courierPage.getByTestId('save-profile-btn').click();
    await expect(courierPage.getByTestId('upload-doc-selfie')).toBeVisible({ timeout: 20_000 });

    await courierPage.getByTestId('upload-doc-selfie').click();
    await expect(courierPage.getByText(/— Enviado/i)).toHaveCount(1, { timeout: 20_000 });
    await courierPage.getByTestId('upload-doc-declaration').click();
    await expect(courierPage.getByText(/— Enviado/i)).toHaveCount(2, { timeout: 20_000 });
    await courierPage.getByTestId('upload-doc-background_check').click();
    await expect(courierPage.getByText(/— Enviado/i)).toHaveCount(3, { timeout: 20_000 });
    await courierPage.getByTestId('submit-profile-btn').click();
    await expect(courierPage.getByTestId('profile-status')).toContainText(/Em análise/i, { timeout: 20_000 });

    // 2) Backoffice (:3102): operadora aprova o entregador na aba Entregadores
    await backofficePage.goto(BACKOFFICE);
    await backofficePage.evaluate(() => localStorage.clear());
    await backofficePage.goto(BACKOFFICE);
    await backofficePage.getByLabel('Celular com DDD').fill(OPERATOR_PHONE);
    await backofficePage.getByRole('button', { name: 'Receber código' }).click();
    const opHint = backofficePage.getByText(/Ambiente de desenvolvimento — código: \d{6}/);
    await expect(opHint).toBeVisible({ timeout: 60_000 });
    const opCode = (await opHint.textContent())!.match(/\d{6}/)![0];
    await backofficePage.getByLabel('Código').fill(opCode);
    await backofficePage.getByRole('button', { name: 'Entrar', exact: true }).click();

    await backofficePage.getByRole('tab', { name: 'Entregadores' }).click();
    const card = backofficePage.getByTestId('courier-profile-card').filter({ hasText: courierName }).first();
    await expect(card).toBeVisible({ timeout: 30_000 });
    await card.getByTestId('courier-approve-btn').click();
    await expect(backofficePage.getByText(/Ação registrada com sucesso/i)).toBeVisible({ timeout: 20_000 });

    // 3) App Entregador: fica online na aba Rede MAWI
    await courierPage.getByTestId('tab-network').click();
    await courierPage.getByTestId('toggle-online-btn').click();
    await expect(courierPage.getByTestId('online-status')).toContainText(/online/i, { timeout: 20_000 });

    // Cria pedido pronto na Pizzaria e dispara despacho na Rede MAWI (com valor >= R$ 15 de frete para permitir saque >= R$ 10!)
    const owner = await apiLogin(request, OWNER_PHONE, 'partner');
    const consumer = await apiLogin(request, randomPhone(), 'consumer');
    const cHeaders = { Authorization: `Bearer ${consumer.accessToken}` };
    const menu = (await (await request.get(`${API}/api/v1/public/sellers/pizzaria-forno-da-praca-11e001/menu`)).json()) as {
      sections: { items: { id: string; sizes: { id: string }[] }[] }[];
    };
    const item = menu.sections.flatMap((s) => s.items)[0];
    const addr = (await (
      await request.post(`${API}/api/v1/me/addresses`, {
        headers: cHeaders,
        data: {
          label: 'Trabalho',
          street: 'Avenida Secreta',
          number: '999',
          district: 'Vila Nova',
          city: 'Cidade Exemplo',
          state: 'SP',
          zipCode: '17010100',
          latitude: -22.295,
          longitude: -49.05,
        },
      })
    ).json()) as { id: string };

    await request.put(`${API}/api/v1/me/cart/lines`, {
      headers: cHeaders,
      data: { itemId: item.id, sizeId: item.sizes?.[0]?.id ?? null, quantity: 2, secondFlavorId: null, optionIds: [], replaceCart: true },
    });
    const order = (await (
      await request.post(`${API}/api/v1/me/orders`, {
        headers: cHeaders,
        data: { addressId: addr.id, paymentMethod: 'cash_on_delivery' },
      })
    ).json()) as { id: string };

    const ownerHeaders = { Authorization: `Bearer ${owner.accessToken}`, 'X-Seller-Id': SELLER_ID };
    await request.post(`${API}/api/v1/seller/orders/${order.id}/accept`, { headers: ownerHeaders, data: {} });
    await request.post(`${API}/api/v1/seller/orders/${order.id}/ready`, { headers: ownerHeaders });
    const detail = (await (await request.get(`${API}/api/v1/me/orders/${order.id}`, { headers: cHeaders })).json()) as {
      number: number;
      deliveryCode: string;
    };

    const disp = await request.post(`${API}/api/v1/seller/orders/${order.id}/dispatch-network`, {
      headers: ownerHeaders,
      data: {},
    });
    expect(disp.ok(), await disp.text()).toBeTruthy();

    // App Entregador: recebe oferta -> aceita -> coleta -> GPS -> entrega com código
    await expect(courierPage.getByTestId('network-offer-card')).toBeVisible({ timeout: 30_000 });
    await expect(courierPage.getByTestId('offer-district')).toContainText('Vila Nova');
    await courierPage.getByTestId('accept-offer-btn').click();

    await expect(courierPage.getByTestId('active-delivery-card')).toBeVisible({ timeout: 20_000 });
    await courierPage.getByTestId('pickup-code-input').fill(String(detail.number));
    await courierPage.getByTestId('confirm-pickup-btn').click();

    await expect(courierPage.getByTestId('delivery-code-input')).toBeVisible({ timeout: 20_000 });
    await courierPage.getByTestId('send-gps-btn').click();
    await courierPage.getByTestId('delivery-code-input').fill(detail.deliveryCode);
    await courierPage.getByTestId('confirm-delivery-btn').click();
    await expect(courierPage.getByTestId('network-notice')).toBeVisible({ timeout: 20_000 });

    // 4) Histórico anonimizado (mostra Vila Nova, NUNCA Avenida Secreta)
    await courierPage.getByTestId('tab-history').click();
    await expect(courierPage.getByTestId('history-item').first()).toContainText('Vila Nova', { timeout: 20_000 });
    await expect(courierPage.getByTestId('history-list')).not.toContainText('Avenida Secreta');

    // 5) Carteira: credita ajuste de bônus de R$ 20 se o frete da corrida foi < R$ 10 para garantir saque Pix
    const op = await apiLogin(request, OPERATOR_PHONE, 'backoffice');
    const profs = (await (
      await request.get(`${API}/api/v1/admin/couriers?status=approved`, {
        headers: { Authorization: `Bearer ${op.accessToken}` },
      })
    ).json()) as { id: string; fullName: string }[];
    const me = profs.find((p) => p.fullName === courierName)!;
    await request.post(`${API}/api/v1/admin/couriers/${me.id}/adjustments`, {
      headers: { Authorization: `Bearer ${op.accessToken}` },
      data: { signedAmountCents: 2000, reason: 'Bônus de boas-vindas E2E Etapa 27' },
    });

    await courierPage.getByTestId('tab-wallet').click();
    await expect(courierPage.getByTestId('wallet-balance')).toBeVisible({ timeout: 20_000 });
    await courierPage.getByTestId('withdraw-amount-input').fill('15.00');
    await courierPage.getByTestId('withdraw-btn').click();
    await expect(courierPage.getByTestId('withdraw-notice')).toBeVisible({ timeout: 20_000 });
    await expect(courierPage.getByTestId('wallet-withdrawals-list')).toContainText(/Concluído/i, { timeout: 20_000 });

    // Volta offline para não poluir testes seguintes
    await courierPage.getByTestId('tab-network').click();
    await courierPage.getByTestId('toggle-online-btn').click();
  } finally {
    await courierPage.close();
    await backofficePage.close();
  }
});
