import { expect, test } from '@playwright/test';

/**
 * SPEC-SRC-001 (F3-BE-03 — Busca de produtos e lojas no site):
 * - Visitante abre a home e navega para /busca pelo cabeçalho.
 * - Digita "ventiladr" (com erro de digitação) e encontra "Ventilador de mesa 30 cm" do Bazar Central.
 * - Limpa a busca, filtra por faceta de categoria e confere aba Lojas.
 */

const WEB = 'http://localhost:3100';

test('SPEC-SRC-001: busca com tolerância a erro de digitação, facetas e lojas em /busca', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Validação única da busca pública');
  test.setTimeout(120_000);

  await page.goto(WEB);
  await page.getByTestId('nav-search').click();
  await expect(page).toHaveURL(/\/busca/, { timeout: 60_000 });

  // Lista inicial carregada do Typesense com os produtos demo.
  await expect(page.getByTestId('search-product-card').first()).toBeVisible({ timeout: 20_000 });

  // Busca com erro de digitação ("ventiladr") encontra "Ventilador de mesa 30 cm".
  await page.getByTestId('search-input').fill('ventiladr');
  await page.getByTestId('search-submit').click();
  await expect(page.getByTestId('search-product-card').filter({ hasText: 'Ventilador de mesa 30 cm' }).first()).toBeVisible({ timeout: 15_000 });

  // Limpa texto, aplica filtro "Somente em estoque" e faceta "Utilidades domésticas".
  await page.getByTestId('search-input').fill('');
  await page.getByTestId('search-submit').click();
  await page.getByTestId('filter-in-stock').click();
  const utilidades = page.getByTestId('facet-category').filter({ hasText: 'Utilidades domésticas' }).first();
  await expect(utilidades).toBeVisible({ timeout: 15_000 });
  await utilidades.click();
  await expect(page.getByTestId('search-product-card').filter({ hasText: 'Garrafa térmica 1 L' }).first()).toBeVisible({ timeout: 15_000 });

  // Aba Lojas lista o Bazar Central.
  await page.getByTestId('search-tab-stores').click();
  await expect(page.getByTestId('search-store-card').filter({ hasText: 'Bazar Central' }).first()).toBeVisible({ timeout: 15_000 });
});
