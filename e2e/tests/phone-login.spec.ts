import { expect, test } from '@playwright/test';

/** SPEC-IDN-001 no Portal do Parceiro: login por telefone, nome, sessão retomada e sair. */
test('CA_IDN_01 entra com celular e código, retoma a sessão e sai', async ({ page }) => {
  const phone = `119${Math.floor(10_000_000 + Math.random() * 89_999_999)}`;
  await page.goto('/');
  await page.evaluate(() => localStorage.clear());
  await page.goto('/');

  await page.getByLabel('Celular com DDD').fill(phone);
  await page.getByRole('button', { name: 'Receber código' }).click();
  const hint = page.getByText(/Ambiente de desenvolvimento — código: \d{6}/);
  await expect(hint).toBeVisible();
  const code = (await hint.textContent())!.match(/\d{6}/)![0];
  await page.getByLabel('Código').fill(code);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();

  await expect(page.getByRole('heading', { name: 'Olá!' })).toBeVisible();
  await page.getByLabel('Como podemos te chamar?').fill('Teste E2E');
  await page.getByRole('button', { name: 'Salvar' }).click();
  await expect(page.getByRole('heading', { name: 'Olá, Teste E2E!' })).toBeVisible();

  await page.reload();
  await expect(page.getByRole('heading', { name: 'Olá, Teste E2E!' })).toBeVisible();
  await expect(page.getByText('(este aparelho)')).toBeVisible();

  await page.getByRole('button', { name: 'Sair' }).click();
  await expect(page.getByRole('button', { name: 'Receber código' })).toBeVisible();
});

test('código errado mostra a mensagem da API em pt-BR', async ({ page }) => {
  const phone = `119${Math.floor(10_000_000 + Math.random() * 89_999_999)}`;
  await page.goto('/');
  await page.evaluate(() => localStorage.clear());
  await page.goto('/');
  await page.getByLabel('Celular com DDD').fill(phone);
  await page.getByRole('button', { name: 'Receber código' }).click();
  const hint = page.getByText(/Ambiente de desenvolvimento — código: \d{6}/);
  await expect(hint).toBeVisible();
  const right = (await hint.textContent())!.match(/\d{6}/)![0];
  await page.getByLabel('Código').fill(right === '000000' ? '111111' : '000000');
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
  await expect(page.getByText('Código incorreto.')).toBeVisible();
});
