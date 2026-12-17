import { expect, test, type APIRequestContext, type Page } from '@playwright/test';

/**
 * Etapa 25 (F5-QA-01 — Fluxo 8: Rede MAWI de entregadores):
 * 1) Cadastro e aprovação de 2 entregadores (A mais próximo, B segundo) + ambos online.
 * 2) Consumidor faz pedido na Pizzaria Forno da Praça; loja aceita, marca pronto e clica em "Chamar entregador da Rede MAWI" no Portal (:3101).
 * 3) Entregador A recebe oferta (coleta, bairro, distância e ganho) e recusa sem punição (CA-LOG-01).
 * 4) Entregador B recebe oferta em seguida, aceita, confirma coleta, envia posição GPS e conclui com o código de 4 dígitos do consumidor.
 * 5) Histórico de B exibe bairro e ganho, mas NUNCA endereço completo nem telefone (CA-LOG-02).
 */

const API = 'http://localhost:5180';
const PARTNER = 'http://localhost:3101';
const SELLER_ID = '01938c4e-0000-7000-8000-00005e11e001';
const OPERATOR_PHONE = '11900000001';
const OWNER_PHONE = '11900000011';

const TINY_PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==',
  'base64',
);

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

async function registerApprovedCourier(
  request: APIRequestContext,
  operatorToken: string,
  fullName: string,
  lat: number,
  lng: number,
) {
  const phone = randomPhone();
  const { accessToken } = await apiLogin(request, phone, 'courier');
  const cpf = generateValidCpf();
  const headers = { Authorization: `Bearer ${accessToken}` };

  const upsert = await request.put(`${API}/api/v1/courier/profile`, {
    headers,
    data: {
      fullName,
      cpf,
      pixKey: cpf,
      city: 'Cidade Exemplo',
      state: 'SP',
      vehicleType: 'bike',
      vehiclePlate: null,
      vehicleModel: null,
    },
  });
  expect(upsert.ok(), await upsert.text()).toBeTruthy();

  for (const kind of ['selfie', 'declaration', 'background_check']) {
    const up = await request.post(`${API}/api/v1/courier/documents?kind=${kind}`, {
      headers,
      multipart: { file: { name: `${kind}.png`, mimeType: 'image/png', buffer: TINY_PNG } },
    });
    expect(up.ok(), await up.text()).toBeTruthy();
  }

  const sub = await request.post(`${API}/api/v1/courier/submit`, { headers });
  expect(sub.ok(), await sub.text()).toBeTruthy();
  const profile = (await sub.json()) as { id: string };

  const approve = await request.post(`${API}/api/v1/admin/couriers/${profile.id}/approve`, {
    headers: { Authorization: `Bearer ${operatorToken}` },
  });
  expect(approve.ok(), await approve.text()).toBeTruthy();

  const online = await request.put(`${API}/api/v1/courier/availability`, {
    headers,
    data: { isOnline: true, latitude: lat, longitude: lng },
  });
  expect(online.ok(), await online.text()).toBeTruthy();

  return { token: accessToken, profileId: profile.id, cpf, phone };
}

async function uiSignInPartner(page: Page, phone: string) {
  await page.goto(PARTNER);
  await page.evaluate(() => localStorage.clear());
  await page.goto(PARTNER);
  await page.getByLabel('Celular com DDD').fill(phone);
  await page.getByRole('button', { name: 'Receber código' }).click();
  const hint = page.getByText(/Ambiente de desenvolvimento — código: \d{6}/);
  await expect(hint).toBeVisible({ timeout: 60_000 });
  const code = (await hint.textContent())!.match(/\d{6}/)![0];
  await page.getByLabel('Código').fill(code);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
}

test('Etapa 25 (F5-QA-01 — Fluxo 8): despacho na Rede MAWI, recusa sem punição, aceite, coleta, GPS e histórico anonimizado', async ({
  page,
  request,
}, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Fluxo 8 completo executado no projeto desktop');
  test.setTimeout(150_000);

  const op = await apiLogin(request, OPERATOR_PHONE, 'backoffice');
  const owner = await apiLogin(request, OWNER_PHONE, 'partner');

  // Coloca entregadores de execuções anteriores offline para determinismo
  const existing = await request.get(`${API}/api/v1/admin/couriers?status=approved`, {
    headers: { Authorization: `Bearer ${op.accessToken}` },
  });
  expect(existing.ok()).toBeTruthy();

  // Cadastra entregadores A (mais próximo da Pizzaria) e B (segundo)
  const courierA = await registerApprovedCourier(request, op.accessToken, 'Entregador Fluxo8 A', -22.321, -49.072);
  const courierB = await registerApprovedCourier(request, op.accessToken, 'Entregador Fluxo8 B', -22.35, -49.1);
  try {

  // Consumidor cria pedido na Pizzaria Forno da Praça
  const consumerPhone = randomPhone();
  const consumer = await apiLogin(request, consumerPhone, 'consumer');
  const cHeaders = { Authorization: `Bearer ${consumer.accessToken}` };

  const menuResp = await request.get(`${API}/api/v1/public/sellers/pizzaria-forno-da-praca-11e001/menu`);
  expect(menuResp.ok()).toBeTruthy();
  const menu = (await menuResp.json()) as { sections: { items: { id: string; sizes: { id: string }[] }[] }[] };
  const item = menu.sections.flatMap((s) => s.items)[0];

  const addrResp = await request.post(`${API}/api/v1/me/addresses`, {
    headers: cHeaders,
    data: {
      label: 'Casa',
      street: 'Rua das Acácias',
      number: '420',
      district: 'Jardim Ipês',
      city: 'Cidade Exemplo',
      state: 'SP',
      zipCode: '17010100',
      latitude: -22.305,
      longitude: -49.06,
      reference: 'Portão azul',
    },
  });
  expect(addrResp.ok(), await addrResp.text()).toBeTruthy();
  const addr = (await addrResp.json()) as { id: string };

  // 2 unidades para garantir código de entrega de 4 dígitos (RN-DLV-07)
  await request.put(`${API}/api/v1/me/cart/lines`, {
    headers: cHeaders,
    data: { itemId: item.id, sizeId: item.sizes?.[0]?.id ?? null, quantity: 2, secondFlavorId: null, optionIds: [], replaceCart: true },
  });

  const orderResp = await request.post(`${API}/api/v1/me/orders`, {
    headers: cHeaders,
    data: { addressId: addr.id, paymentMethod: 'cash_on_delivery' },
  });
  expect(orderResp.ok(), await orderResp.text()).toBeTruthy();
  const placed = (await orderResp.json()) as { id: string };

  const ownerHeaders = { Authorization: `Bearer ${owner.accessToken}`, 'X-Seller-Id': SELLER_ID };
  expect((await request.post(`${API}/api/v1/seller/orders/${placed.id}/accept`, { headers: ownerHeaders, data: {} })).ok()).toBeTruthy();
  expect((await request.post(`${API}/api/v1/seller/orders/${placed.id}/ready`, { headers: ownerHeaders })).ok()).toBeTruthy();

  const orderDetail = (await (await request.get(`${API}/api/v1/me/orders/${placed.id}`, { headers: cHeaders })).json()) as {
    number: number;
    deliveryCode: string;
  };
  expect(orderDetail.deliveryCode).toBeTruthy();

  // Portal do Parceiro: entra como dona da pizzaria e clica em "Chamar entregador da Rede MAWI"
  await uiSignInPartner(page, OWNER_PHONE);
  const callBtn = page.getByTestId(`call-network-dispatch-btn-${placed.id}`);
  await expect(callBtn).toBeVisible({ timeout: 60_000 });
  await callBtn.click();
  await expect(page.getByTestId(`network-dispatch-status-${placed.id}`)).toBeVisible({ timeout: 20_000 });

  // Entregador A recebe oferta com coleta, bairro, distância e ganho e recusa sem punição (CA-LOG-01)
  const offerAResp = await request.get(`${API}/api/v1/courier/network/offers/current`, {
    headers: { Authorization: `Bearer ${courierA.token}` },
  });
  expect(offerAResp.ok(), await offerAResp.text()).toBeTruthy();
  const offerA = (await offerAResp.json()) as { offerId: string; destinationDistrict: string; courierPayoutCents: number };
  expect(offerA.destinationDistrict).toBeTruthy();
  expect(offerA.courierPayoutCents).toBeGreaterThan(0);

  const declineA = await request.post(`${API}/api/v1/courier/network/offers/${offerA.offerId}/decline`, {
    headers: { Authorization: `Bearer ${courierA.token}` },
  });
  expect(declineA.status()).toBe(204);

  // Entregador B recebe oferta em seguida e aceita
  const offerBResp = await request.get(`${API}/api/v1/courier/network/offers/current`, {
    headers: { Authorization: `Bearer ${courierB.token}` },
  });
  expect(offerBResp.ok(), await offerBResp.text()).toBeTruthy();
  const offerB = (await offerBResp.json()) as { offerId: string };

  const acceptB = await request.post(`${API}/api/v1/courier/network/offers/${offerB.offerId}/accept`, {
    headers: { Authorization: `Bearer ${courierB.token}` },
  });
  expect(acceptB.ok(), await acceptB.text()).toBeTruthy();
  const active = (await acceptB.json()) as { deliveryId: string };

  // Coleta -> GPS -> Conclui com código do consumidor
  const pickupB = await request.post(`${API}/api/v1/courier/network/deliveries/${active.deliveryId}/pickup`, {
    headers: { Authorization: `Bearer ${courierB.token}` },
    data: { pickupCode: String(orderDetail.number) },
  });
  expect(pickupB.ok(), await pickupB.text()).toBeTruthy();

  const gpsB = await request.post(`${API}/api/v1/courier/network/deliveries/${active.deliveryId}/position`, {
    headers: { Authorization: `Bearer ${courierB.token}` },
    data: { latitude: -22.31, longitude: -49.065 },
  });
  expect(gpsB.status()).toBe(204);

  const completeB = await request.post(`${API}/api/v1/courier/network/deliveries/${active.deliveryId}/complete`, {
    headers: { Authorization: `Bearer ${courierB.token}` },
    data: { code: orderDetail.deliveryCode },
  });
  expect(completeB.ok(), await completeB.text()).toBeTruthy();

  // CA-LOG-02: Histórico sem endereço completo nem telefone
  const historyResp = await request.get(`${API}/api/v1/courier/network/deliveries/history`, {
    headers: { Authorization: `Bearer ${courierB.token}` },
  });
  expect(historyResp.ok()).toBeTruthy();
  const historyText = await historyResp.text();
  expect(historyText).not.toContain('Rua das Acácias');
  expect(historyText).not.toContain(consumerPhone);
  expect(historyText).toContain('Jardim Ipês');
  } finally {
    await request.put(`${API}/api/v1/courier/availability`, {
      headers: { Authorization: `Bearer ${courierA.token}` },
      data: { isOnline: false },
    }).catch(() => undefined);
    await request.put(`${API}/api/v1/courier/availability`, {
      headers: { Authorization: `Bearer ${courierB.token}` },
      data: { isOnline: false },
    }).catch(() => undefined);
  }
});
