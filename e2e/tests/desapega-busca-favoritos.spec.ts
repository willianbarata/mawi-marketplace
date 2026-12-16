import { expect, test, type Page } from '@playwright/test';

/**
 * Etapa 21 (SPEC-CLS-002 / F4-BE-04 — Busca do Desapega, favoritos e alertas de busca salva):
 * - Comprador entra em /desapega, busca com erro de digitação ("notebuk") e encontra o Notebook demo indexado no Typesense.
 * - Salva um alerta de busca salva diretamente pela barra de busca.
 * - Abre o anúncio, clica em "Salvar favorito" e verifica que tanto o favorito quanto o alerta aparecem em /desapega/favoritos.
 */

const WEB = 'http://localhost:3100';

function randomPhone(): string {
  return `119${Math.floor(10_000_000 + Math.random() * 89_000_000)}`;
}

async function uiSignIn(page: Page, url: string, phone: string) {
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

test('Etapa 21 (SPEC-CLS-002): busca com typo no Typesense, salvar alerta e favoritar anúncio', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Fluxo E2E Busca Desapega executado no projeto desktop');
  test.setTimeout(180_000);

  const buyerPhone = randomPhone();
  const alertTitle = `Alerta Notebook ${Date.now().toString().slice(-4)}`;

  await uiSignIn(page, `${WEB}/entrar?next=/desapega`, buyerPhone);
  await expect(page).toHaveURL(/\/desapega/, { timeout: 60_000 });

  // Busca com erro de digitação ("notebuk") no Typesense
  await page.getByTestId('classifieds-search-input').fill('notebuk');
  await page.getByTestId('classifieds-search-submit').click();

  const notebookCard = page.getByTestId('classifieds-card').filter({ hasText: /Notebook Ultrafino/i }).first();
  await expect(notebookCard).toBeVisible({ timeout: 30_000 });

  // Salva alerta de busca salva
  await page.getByTestId('save-search-alert-toggle').click();
  await page.getByTestId('save-search-alert-name').fill(alertTitle);
  await page.getByTestId('save-search-alert-submit').click();
  await expect(page.getByTestId('save-search-alert-success')).toBeVisible({ timeout: 15_000 });

  // Abre o anúncio e favorita
  await notebookCard.click();
  await expect(page.getByTestId('listing-detail-title')).toContainText(/Notebook Ultrafino/i, { timeout: 60_000 });

  const favBtn = page.getByTestId('favorite-listing-btn');
  await expect(favBtn).toBeVisible({ timeout: 15_000 });
  await favBtn.click();
  await expect(favBtn).toHaveText('Nos favoritos', { timeout: 15_000 });

  // Navega para /desapega/favoritos e valida favorito + alerta salvo
  await page.goto(`${WEB}/desapega/favoritos`);
  await expect(page.getByTestId('favorite-item-card').filter({ hasText: /Notebook Ultrafino/i }).first()).toBeVisible({
    timeout: 60_000,
  });
  await expect(page.getByTestId('saved-alert-card').filter({ hasText: alertTitle }).first()).toBeVisible({
    timeout: 15_000,
  });
});
