import { expect, test, type Page } from '@playwright/test';

/** Fluxo de exemplo da F0 (F0-QA-01): login de demonstração → cadastro de produto → isolamento entre empresas. */
async function loginAs(page: Page, accountName: string) {
  await page.goto('/');
  await page.evaluate(() => localStorage.clear());
  await page.goto('/');
  await page.getByText(accountName).click();
}

test('lojista cadastra um produto e outra empresa não o vê', async ({ page }, testInfo) => {
  const product = `Produto E2E ${testInfo.project.name} ${Date.now()}`;

  await loginAs(page, 'Marina (dona da pizzaria)');
  await expect(page.getByRole('heading', { name: 'Pizzaria Forno da Praça' })).toBeVisible();
  await page.getByLabel('Nome').fill(product);
  await page.getByLabel('Preço').fill('19,90');
  await page.getByRole('button', { name: 'Adicionar item' }).click();
  await expect(page.getByText(product)).toBeVisible();
  await expect(page.getByText('R$ 19,90').first()).toBeVisible();

  await page.getByRole('button', { name: 'Sair' }).click();
  await loginAs(page, 'Carlos (revenda de água e gás)');
  await expect(page.getByRole('heading', { name: 'Água & Gás Nascente' })).toBeVisible();
  await expect(page.getByText('Gás P13 (troca)')).toBeVisible();
  await expect(page.getByText(product)).toHaveCount(0);
});

test('validação do formulário em pt-BR', async ({ page }) => {
  await loginAs(page, 'Marina (dona da pizzaria)');
  await page.getByRole('button', { name: 'Adicionar item' }).click();
  await expect(page.getByText('Informe o nome.')).toBeVisible();
});
