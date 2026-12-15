import { expect, test, type Page } from '@playwright/test';

/** SPEC-CAT-001 (cardápio) e SPEC-TAX-001 (categorias) nas telas. */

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

async function pick(page: Page, label: string, option: string) {
  await page.getByRole('combobox', { name: label }).click();
  await page.getByRole('option', { name: option, exact: true }).click();
}

test('menu-editor: dona monta seção, cadastra item, publica e esgota', async ({ page }, testInfo) => {
  const section = `E2E ${testInfo.project.name} ${Date.now()}`;
  const item = `Esfiha ${testInfo.project.name} ${Date.now()}`;

  await signIn(page, 'http://localhost:3101/', '11900000011'); // Marina, dona da pizzaria demo
  await page.getByRole('tab', { name: 'Cardápio' }).click();
  await expect(page.getByRole('heading', { name: 'Pizzas', exact: true })).toBeVisible();

  await page.getByLabel('Nova seção').fill(section);
  await page.getByRole('button', { name: 'Adicionar seção' }).click();
  await expect(page.getByRole('heading', { name: section })).toBeVisible();

  await page.getByRole('button', { name: 'Novo item' }).click();
  const form = page.getByRole('form', { name: 'Novo item' });
  await form.getByLabel('Nome').fill(item);
  await pick(page, 'Seção', section);
  await pick(page, 'Categoria MAWI', 'Restaurantes › Lanches');
  await form.getByLabel('Preço (R$)').fill('8,50');
  await form.getByRole('button', { name: 'Salvar' }).click();
  await expect(page.getByText('Cardápio salvo.')).toBeVisible();

  const row = page.getByTestId('menu-item').filter({ hasText: item });
  await expect(row.getByText('Rascunho')).toBeVisible();
  await row.getByRole('button', { name: 'Publicar' }).click();
  await expect(row.getByText('No ar')).toBeVisible();
  await expect(row.getByText('R$ 8,50')).toBeVisible();
  await row.getByRole('button', { name: 'Esgotar' }).click();
  await expect(row.getByText('Esgotado')).toBeVisible();
  await row.getByRole('button', { name: 'Excluir' }).click();
  await expect(row).toHaveCount(0);
});

/** PNG 2×2 válido (a API decodifica a imagem antes de aceitar). */
const tinyPng = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==', 'base64');

test('fotos-do-cardapio: dona envia foto do item e a vitrine mostra a capa', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name === 'mobile', 'Envio de arquivo coberto no desktop; o fluxo é o mesmo.');
  const section = `Fotos ${Date.now()}`;
  const item = `Esfiha com foto ${Date.now()}`;

  await signIn(page, 'http://localhost:3101/', '11900000011'); // Marina, dona da pizzaria demo
  await page.getByRole('tab', { name: 'Cardápio' }).click();
  await page.getByLabel('Nova seção').fill(section);
  await page.getByRole('button', { name: 'Adicionar seção' }).click();
  await page.getByRole('button', { name: 'Novo item' }).click();
  const form = page.getByRole('form', { name: 'Novo item' });
  await form.getByLabel('Nome').fill(item);
  await pick(page, 'Seção', section);
  await pick(page, 'Categoria MAWI', 'Restaurantes › Lanches');
  await form.getByLabel('Preço (R$)').fill('9,00');
  await expect(form.getByText('Salve o item para adicionar fotos.')).toBeVisible();
  await form.getByRole('button', { name: 'Salvar' }).click();

  const row = page.getByTestId('menu-item').filter({ hasText: item });
  await row.getByRole('button', { name: 'Publicar' }).click();
  await expect(row.getByText('No ar')).toBeVisible();
  await row.getByRole('button', { name: 'Editar' }).click();
  await page.getByTestId('item-photo-input').setInputFiles({ name: 'esfiha.png', mimeType: 'image/png', buffer: tinyPng });
  await expect(page.getByTestId('item-photo')).toHaveCount(1);

  // Vitrine do app MAWI (web): a capa vem da rota pública de arquivos, já como miniatura.
  const thumb = page.waitForResponse((r) => /\/api\/v1\/files\/public\/catalog\/.+_thumb\.jpg$/.test(r.url()) && r.status() === 200);
  await page.goto('http://localhost:8082/store/pizzaria-forno-da-praca-11e001');
  await expect(page.getByLabel(item)).toBeVisible({ timeout: 15_000 });
  await thumb;

  await page.goto('http://localhost:3101/');
  await page.getByRole('tab', { name: 'Cardápio' }).click();
  const created = page.getByTestId('menu-item').filter({ hasText: item });
  await created.getByRole('button', { name: 'Excluir' }).click();
  await expect(created).toHaveCount(0);
});

test('categorias: operadora vê a árvore da Entrega com a regra do gás e o histórico', async ({ page }) => {
  await signIn(page, 'http://localhost:3102/', '11900000001'); // Olívia, operadora
  await page.getByRole('tab', { name: 'Categorias' }).click();
  const gas = page.getByRole('button', { name: /^Gás de cozinha/ });
  await expect(gas).toContainText('Autorização ANP (revenda de gás)');
  await gas.click();
  await expect(page.getByRole('heading', { name: /Gás de cozinha/ })).toBeVisible();
  await expect(page.getByRole('checkbox', { name: 'Autorização ANP (revenda de gás)' })).toBeChecked();
  await expect(page.getByRole('list', { name: 'Histórico' })).toBeVisible();
});

test('cardapio-publico: consumidor vê o cardápio da pizzaria no App MAWI', async ({ page }) => {
  await page.goto('http://localhost:8082/store/pizzaria-forno-da-praca-11e001');
  await expect(page.getByText('Pizzaria Forno da Praça').locator('visible=true').first()).toBeVisible({ timeout: 60_000 });
  await expect(page.getByText('Calabresa', { exact: true }).locator('visible=true')).toBeVisible();
  await expect(page.getByText(/Média R\$\s?49,90 · Grande R\$\s?59,90/).locator('visible=true').first()).toBeVisible();
});
