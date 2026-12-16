import { describe, expect, it } from 'vitest';
import { suggestCategoryAndPrice } from './classifieds-suggest';

const categories = [
  { id: 'c1', name: 'Celulares e eletrônicos' },
  {
    id: 'c2',
    name: 'Para sua casa',
    children: [{ id: 'c3', name: 'Móveis' }],
  },
  { id: 'c4', name: 'Esportes e lazer' },
];

describe('F4-APP-01 sugestão de categoria e preço no Desapega', () => {
  it('sugere categoria e faixa a partir de palavras-chave do título', () => {
    const res = suggestCategoryAndPrice('Notebook Lenovo 16GB', categories);
    expect(res).toEqual({
      categoryId: 'c1',
      categoryName: 'Celulares e eletrônicos',
      minPriceCents: 80_000,
      maxPriceCents: 350_000,
    });
  });

  it('refina faixa de preço pela mediana quando há anúncios similares', () => {
    const res = suggestCategoryAndPrice('Mesa de jantar madeira', categories, [90_000, 100_000, 120_000]);
    expect(res).toEqual({
      categoryId: 'c3',
      categoryName: 'Móveis',
      minPriceCents: 80_000,
      maxPriceCents: 120_000,
    });
  });

  it('retorna null para títulos curtos ou sem correspondência', () => {
    expect(suggestCategoryAndPrice('Oi', categories)).toBeNull();
    expect(suggestCategoryAndPrice('Objeto genérico sem pista', categories)).toBeNull();
  });
});
