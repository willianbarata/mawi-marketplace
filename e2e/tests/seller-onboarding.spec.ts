import { expect, test, type Page } from '@playwright/test';

/** SPEC-SEL-001 §7: cadastro completo da loja no Portal do Parceiro e aprovação no Backoffice. */

/** CNPJ válido aleatório (dígitos verificadores calculados; raiz fora das reservadas do simulador). */
function randomCnpj(): string {
  const base = `${Math.floor(30_000_000 + Math.random() * 69_999_999)}0001`;
  const digit = (value: string, weights: number[]) => {
    const rest = weights.reduce((sum, w, i) => sum + Number(value[i]) * w, 0) % 11;
    return rest < 2 ? 0 : 11 - rest;
  };
  const dv1 = digit(base, [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2]);
  const dv2 = digit(`${base}${dv1}`, [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2]);
  return `${base}${dv1}${dv2}`;
}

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

test('seller-onboarding: lojista cadastra e envia; operadora aprova; loja fica aprovada', async ({ page }) => {
  const phone = `119${Math.floor(10_000_000 + Math.random() * 89_999_999)}`;
  const tradeName = `Loja E2E ${Date.now() % 100_000}`;

  await signIn(page, 'http://localhost:3101/', phone);
  await page.getByLabel('CNPJ').fill(randomCnpj());
  await page.getByRole('button', { name: 'Continuar' }).click();
  await expect(page.getByText('Rascunho: complete os dados e envie para análise.')).toBeVisible();

  await page.getByLabel('Nome fantasia').fill(tradeName);
  await page.getByLabel('Telefone da loja').fill('(11) 3222-1111');
  await page.getByLabel('CEP').fill('01001-000');
  await page.getByLabel('Rua').fill('Rua das Flores');
  await page.getByLabel('Número').fill('42');
  await page.getByLabel('Bairro').fill('Centro');
  await page.getByLabel('Cidade').fill('Cidade Exemplo');
  await page.getByLabel('UF').fill('SP');
  await page.getByRole('button', { name: 'Enviar para análise' }).click();
  await expect(page.getByText('Em análise pela equipe MAWI (até 24 h úteis).')).toBeVisible();

  await signIn(page, 'http://localhost:3102/', '11900000001');
  await expect(page.getByRole('tab', { name: 'Lojas' })).toBeVisible();
  await page.getByText(tradeName).click();
  await page.getByRole('button', { name: 'Aprovar', exact: true }).click();
  await expect(page.getByText('Aprovada', { exact: false }).first()).toBeVisible();
  await expect(page.getByRole('button', { name: 'Suspender' })).toBeVisible();

  // A sessão do parceiro continua salva no aparelho: ao voltar ao portal, a loja aparece aprovada.
  await page.goto('http://localhost:3101/');
  await expect(page.getByText('Aprovada: sua loja aparece para os clientes.')).toBeVisible();

  // SPEC-AUD-001: o dono vê a atividade da loja (a trilha chega pelo Outbox em alguns segundos).
  await page.getByRole('tab', { name: 'Atividade' }).click();
  await expect(async () => {
    await page.reload();
    await page.getByRole('tab', { name: 'Atividade' }).click();
    await expect(page.getByText('Loja aprovada')).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 30_000 });
  await expect(page.getByText('Loja enviada para análise')).toBeVisible();
  await expect(page.getByText(`Nome fantasia: `, { exact: false }).first()).toBeVisible();
});
