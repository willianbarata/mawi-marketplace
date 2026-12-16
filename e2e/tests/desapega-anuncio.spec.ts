import { expect, test } from '@playwright/test';

/**
 * Etapa 18 (SPEC-CLS-001 / F4-BE-01 — Desapega: ciclo do anúncio):
 * - Vitrine SSR `/desapega` lista anúncios demo publicados com bairro/cidade aproximados.
 * - Usuário entra pelo celular, cria rascunho em `/desapega/novo`, envia foto PNG, publica,
 *   baixa o preço em `/meus-anuncios`, confere preço riscado + privacidade em `/desapega/[slug]`
 *   e marca como vendido (confirmando saída da vitrine pública).
 */

const WEB = 'http://localhost:3100';

// PNG 2x2 válido (mesmo helper verificado em identidade-visual.spec.ts)
const SAMPLE_PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==',
  'base64',
);

test('Etapa 18 (SPEC-CLS-001): ciclo completo do anúncio no Desapega pela web', async ({ page, request }, testInfo) => {
  test.skip(testInfo.project.name !== 'desktop', 'Fluxo completo web executado no projeto desktop');
  test.setTimeout(180_000);

  // 1) Vitrine pública SSR /desapega exibe os anúncios demo semeados.
  await page.goto(`${WEB}/desapega`);
  await expect(page.getByTestId('classifieds-card').first()).toBeVisible({ timeout: 30_000 });
  await expect(page.getByTestId('classifieds-card-location').first()).toContainText('Cidade Exemplo/SP');

  // 2) Clica em "Anunciar grátis" -> redireciona para login -> autentica com celular novo.
  await page.getByTestId('classifieds-new-btn').click();
  await expect(page).toHaveURL(/\/desapega\/novo/, { timeout: 60_000 });
  await page.getByRole('main').getByRole('link', { name: 'Entrar' }).click();
  await expect(page).toHaveURL(/\/entrar\?next=/, { timeout: 60_000 });

  const uniquePhone = `119${Math.floor(10_000_000 + Math.random() * 89_000_000)}`;
  await page.getByLabel('Celular com DDD').fill(uniquePhone);
  await page.getByRole('button', { name: 'Receber código' }).click();
  const hint = page.getByText(/Ambiente de desenvolvimento — código: \d{6}/);
  await expect(hint).toBeVisible({ timeout: 60_000 });
  const code = (await hint.textContent())!.match(/\d{6}/)![0];
  await page.getByLabel('Código').fill(code);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();

  await expect(page).toHaveURL(/\/desapega\/novo/, { timeout: 45_000 });

  // 3) Preenche rascunho na 1ª categoria (Celulares e eletrônicos, exige "Marca") e salva.
  const suffix = Date.now().toString().slice(-6);
  const title = `Fone Bluetooth Studio ${suffix}`;
  await expect(page.getByTestId('listing-title')).toBeVisible({ timeout: 20_000 });
  await page.getByTestId('listing-title').fill(title);
  await page.getByTestId('listing-description').fill('Fone over-ear com cancelamento de ruído, caixa original e pouco uso.');
  await page.getByTestId('listing-price').fill('450,00');

  const marcaField = page.getByTestId('listing-attr-marca');
  if (await marcaField.isVisible().catch(() => false)) {
    await marcaField.fill('Sony');
  }

  await page.getByTestId('listing-district').fill('Jardim América');
  await page.getByTestId('listing-save-btn').click();

  await expect(page.getByTestId('listing-photos-card')).toBeVisible({ timeout: 20_000 });

  // 4) Envia foto PNG e publica.
  await page.getByTestId('listing-photo-input').setInputFiles({
    name: `fone-${suffix}.png`,
    mimeType: 'image/png',
    buffer: SAMPLE_PNG,
  });
  await expect(page.getByTestId('listing-publish-btn')).toBeEnabled({ timeout: 20_000 });
  await page.getByTestId('listing-publish-btn').click();

  const viewPublic = page.getByTestId('listing-view-public-link');
  await expect(viewPublic).toBeVisible({ timeout: 20_000 });
  const publicHref = await viewPublic.getAttribute('href');
  expect(publicHref).toMatch(/^\/desapega\/.+/);

  // 5) Abre detalhe público /desapega/[slug] e valida privacidade (bairro/cidade, sem endereço exato).
  await viewPublic.click();
  await expect(page).toHaveURL(new RegExp(`${publicHref}$`), { timeout: 30_000 });
  await expect(page.getByTestId('listing-detail-title')).toHaveText(title);
  await expect(page.getByTestId('listing-detail-price')).toContainText('450,00');
  await expect(page.getByTestId('listing-detail-location')).toHaveText('Jardim América · Cidade Exemplo/SP');
  await expect(page.getByTestId('listing-privacy-note')).toBeVisible();

  // 6) Vai em /meus-anuncios e reduz o preço para R$ 390,00.
  await page.getByTestId('nav-my-listings').click();
  await expect(page).toHaveURL(/\/meus-anuncios/, { timeout: 30_000 });
  const myCard = page.getByTestId('my-listing-card').filter({ hasText: title }).first();
  await expect(myCard).toBeVisible({ timeout: 20_000 });
  await myCard.getByLabel('Novo preço (R$)').fill('390,00');
  await myCard.getByRole('button', { name: 'Atualizar preço' }).click();
  await expect(myCard.getByTestId('my-listing-price')).toContainText('390,00', { timeout: 20_000 });

  // Confirma redução de preço visível na página pública (preço novo + antigo riscado).
  await page.goto(`${WEB}${publicHref}`);
  await expect(page.getByTestId('listing-detail-price')).toContainText('390,00', { timeout: 20_000 });
  await expect(page.getByTestId('listing-detail-previous-price')).toContainText('450,00');

  // 7) Volta a /meus-anuncios, marca como vendido e confirma remoção da vitrine pública (404).
  await page.goto(`${WEB}/meus-anuncios`);
  const cardAgain = page.getByTestId('my-listing-card').filter({ hasText: title }).first();
  await expect(cardAgain).toBeVisible({ timeout: 20_000 });
  await cardAgain.getByTestId('my-listing-mark-sold').click();
  await expect(cardAgain.getByTestId('my-listing-status')).toHaveText('Vendido', { timeout: 20_000 });

  const afterSold = await request.get(`${WEB}${publicHref}`);
  expect(afterSold.status()).toBe(404);
});
