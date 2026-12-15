import { expect, test, type Page } from '@playwright/test';

/** SPEC-GEO-001: cidade não atendida no App MAWI (CA-GEO-03) e áreas de entrega no Portal do Parceiro. */

async function signIn(page: Page, url: string, phone: string) {
  await page.goto(url);
  await page.evaluate(() => localStorage.clear());
  await page.goto(url);
  await page.getByLabel('Celular com DDD').fill(phone);
  await page.getByRole('button', { name: 'Receber código' }).click();
  const hint = page.getByText(/Ambiente de desenvolvimento — código: \d{6}/);
  await expect(hint).toBeVisible();
  const code = (await hint.textContent())!.match(/\d{6}/)![0];
  await page.getByLabel('Código').fill(code);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
}

test.describe('cidade-nao-atendida', () => {
  // Manaus: nenhuma cidade cadastrada no seed de demonstração.
  test.use({ geolocation: { latitude: -3.1, longitude: -60.02 }, permissions: ['geolocation'] });

  test('CA-GEO-03: fora de cidade atendida mostra "ainda não chegamos" e aceita o Avise-me com consentimento', async ({ page }) => {
    await page.goto('http://localhost:8082/');
    await expect(page.getByText('O MAWI ainda não chegou na sua cidade.')).toBeVisible({ timeout: 60_000 });
    await page.getByTestId('city-options').click();

    await page.getByLabel('Sua cidade').fill('Manaus');
    await page.getByTestId('waitlist-contact').fill(`e2e${Date.now()}@exemplo.com`);
    await page.getByTestId('waitlist-consent').click();
    await page.getByTestId('waitlist-notify').click();
    await expect(page.getByText('Pronto! Avisamos quando chegarmos.')).toBeVisible();

    // Quem preferir pode escolher uma cidade aberta.
    await page.getByText('Cidade Exemplo/SP').click();
    await expect(page.getByText('Você está em Cidade Exemplo/SP.').locator('visible=true')).toBeVisible();
  });
});

test('areas-de-entrega: dona vê o mapa e salva as faixas da loja', async ({ page }) => {
  await signIn(page, 'http://localhost:3101/', '11900000011'); // Marina, dona da pizzaria demo
  await page.getByRole('tab', { name: 'Entrega' }).click();
  await expect(page.getByRole('img', { name: 'Mapa das áreas de entrega da loja' })).toBeVisible();
  await expect(page.getByText('Faixa 1', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Salvar áreas' }).click();
  await expect(page.getByText('Áreas de entrega salvas.')).toBeVisible();
});

test('cidades: operadora vê a cidade aberta com os bairros', async ({ page }) => {
  await signIn(page, 'http://localhost:3102/', '11900000001');
  await page.getByRole('tab', { name: 'Cidades' }).click();
  await expect(page.getByText('Cidade Exemplo/SP', { exact: true })).toBeVisible();
  await expect(page.getByText(/\d+ bairros/)).toBeVisible();
  await expect(page.getByRole('img', { name: /Mapa da cidade Cidade Exemplo/ })).toBeVisible();
});
