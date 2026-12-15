import { expect, test, type Page } from '@playwright/test';

/**
 * SPEC-CAT-002 (F3 Etapa 11 — Catálogo de varejo no Portal do Parceiro):
 * - José (dono do Bazar Central) entra no Portal, escolhe "Bazar Central" e abre a aba "Produtos".
 * - Cria um produto com 2 variações (SKU, preço e estoque), ajusta estoque inline e publica.
 * - Importa planilha CSV com 1 linha válida + 1 linha inválida e confere relatório de erros por linha.
 */

const PORTAL = 'http://localhost:3101';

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

test('SPEC-CAT-002: produto com variações, ajuste de estoque e importação CSV com relatório de erros no Portal', async ({ browser }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Conta demo compartilhada entre projetos');
  test.setTimeout(180_000);

  const portal = await (await browser.newContext({ locale: 'pt-BR', viewport: { width: 1280, height: 900 } })).newPage();
  // José (11900000013) é dono da Lanchonete do Zé e do Bazar Central.
  await signInWeb(portal, PORTAL, '11900000013');
  const storeSelect = portal.getByRole('combobox', { name: /Loja/ });
  await expect(storeSelect).toBeVisible({ timeout: 25_000 });
  if (!(await storeSelect.textContent())?.includes('Bazar Central')) {
    await storeSelect.click();
    await portal.getByRole('option', { name: /Bazar Central/ }).click();
  }

  await portal.getByRole('tab', { name: 'Produtos' }).click();
  await expect(portal.getByTestId('products-tab')).toBeVisible({ timeout: 20_000 });
  // Produtos demo semeados para o Bazar Central aparecem na lista.
  await expect(portal.getByTestId('product-card').filter({ hasText: 'Ventilador de mesa 30 cm' }).first()).toBeVisible({ timeout: 15_000 });

  // Cria produto novo com 2 variações (SKU único por execução).
  const suffix = Math.random().toString(36).slice(2, 7).toUpperCase();
  const skuA = `E2E-A-${suffix}`;
  const skuB = `E2E-B-${suffix}`;
  const productName = `Luminária LED ${suffix}`;

  await portal.getByTestId('new-product-btn').click();
  await expect(portal.getByTestId('product-form')).toBeVisible();
  await portal.getByTestId('product-name').fill(productName);
  await portal.getByTestId('variant-sku-0').fill(skuA);
  await portal.getByTestId('variant-name-0').fill('Branca');
  await portal.getByTestId('variant-price-0').fill('69,90');
  await portal.getByTestId('variant-stock-0').fill('4');

  await portal.getByTestId('add-variant-btn').click();
  await portal.getByTestId('variant-sku-1').fill(skuB);
  await portal.getByTestId('variant-name-1').fill('Preta');
  await portal.getByTestId('variant-price-1').fill('74,90');
  await portal.getByTestId('variant-stock-1').fill('6');

  await portal.getByTestId('save-product-btn').click();
  const card = portal.getByTestId('product-card').filter({ hasText: productName }).first();
  await expect(card).toBeVisible({ timeout: 15_000 });

  // Ajusta estoque inline da primeira variação.
  await portal.getByTestId(`variant-stock-input-${skuA}`).fill('9');
  await portal.getByTestId(`variant-stock-save-${skuA}`).click();
  await expect(card).toContainText('9 disp.', { timeout: 15_000 });

  // Importa CSV com 1 linha válida + 1 linha com preço negativo → exibe resumo + erro da linha 3.
  const csvSku = `CSV-${suffix}`;
  const csv = [
    'sku;nome;variacao;categoria;preco;estoque;publicar',
    `${csvSku};Caneca Térmica ${suffix};Inox 400ml;Utilidades domésticas;49,90;12;sim`,
    `BAD-${suffix};Produto Inválido;U;Utilidades domésticas;-5,00;3;nao`,
  ].join('\r\n');

  await portal.getByTestId('import-file-input').setInputFiles({
    name: 'catalogo-e2e.csv',
    mimeType: 'text/csv',
    buffer: Buffer.from(csv, 'utf-8'),
  });
  await expect(portal.getByTestId('import-summary')).toContainText('Criados: 1 · Atualizados: 0 · Erros: 1', { timeout: 20_000 });
  await expect(portal.getByTestId('import-error-row')).toContainText('Linha 3');
  await expect(portal.getByTestId('product-card').filter({ hasText: `Caneca Térmica ${suffix}` }).first()).toBeVisible({ timeout: 15_000 });
});
