export interface SuggestCategoryNode {
  id: string;
  name: string;
  prohibited?: boolean;
  children?: unknown[];
}

export interface ClassifiedsSuggestion {
  categoryId: string;
  categoryName: string;
  minPriceCents: number;
  maxPriceCents: number;
}

const KEYWORD_HINTS: Array<{ keywords: string[]; categoryMatch: string; minCents: number; maxCents: number }> = [
  {
    keywords: ['iphone', 'celular', 'smartphone', 'samsung', 'notebook', 'laptop', 'macbook', 'tablet', 'monitor', 'pc', 'gamer'],
    categoryMatch: 'celulares',
    minCents: 80_000,
    maxCents: 350_000,
  },
  {
    keywords: ['sofa', 'mesa', 'cadeira', 'armario', 'estante', 'cama', 'rack', 'guarda-roupa', 'poltrona'],
    categoryMatch: 'moveis',
    minCents: 25_000,
    maxCents: 180_000,
  },
  {
    keywords: ['bicicleta', 'bike', 'skate', 'prancha', 'esteira', 'halter', 'patins', 'bola', 'raquete'],
    categoryMatch: 'esportes',
    minCents: 20_000,
    maxCents: 150_000,
  },
  {
    keywords: ['carro', 'moto', 'civic', 'gol', 'onix', 'cg', 'titan', 'hb20', 'pneu'],
    categoryMatch: 'veiculos',
    minCents: 900_000,
    maxCents: 6_500_000,
  },
  {
    keywords: ['apartamento', 'casa', 'kitnet', 'terreno', 'aluguel', 'sobrado'],
    categoryMatch: 'imoveis',
    minCents: 100_000,
    maxCents: 35_000_000,
  },
];

function normalizeText(value: string): string {
  return value
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase();
}

export function flattenAllowedCategories(nodes: SuggestCategoryNode[]): SuggestCategoryNode[] {
  return nodes
    .flatMap((n) => [n, ...((n.children as SuggestCategoryNode[] | undefined) ?? [])])
    .filter((n) => !n.prohibited && !normalizeText(n.name).includes('proibido'));
}

/**
 * Sugestão de categoria e faixa de preço a partir do título e preços de anúncios similares (F4-APP-01).
 */
export function suggestCategoryAndPrice(
  title: string,
  categories: SuggestCategoryNode[],
  similarPricesCents: number[] = [],
): ClassifiedsSuggestion | null {
  const clean = normalizeText(title.trim());
  if (clean.length < 3 || categories.length === 0) return null;

  const flat = flattenAllowedCategories(categories);
  const hint = KEYWORD_HINTS.find((h) => h.keywords.some((kw) => clean.includes(kw)));
  if (!hint) return null;

  const cat = flat.find((c) => normalizeText(c.name).includes(hint.categoryMatch));
  if (!cat) return null;

  const validPrices = similarPricesCents.filter((p) => Number.isFinite(p) && p > 0).sort((a, b) => a - b);
  if (validPrices.length >= 2) {
    const median = validPrices[Math.floor(validPrices.length / 2)]!;
    return {
      categoryId: cat.id,
      categoryName: cat.name,
      minPriceCents: Math.round(median * 0.8),
      maxPriceCents: Math.round(median * 1.2),
    };
  }

  return {
    categoryId: cat.id,
    categoryName: cat.name,
    minPriceCents: hint.minCents,
    maxPriceCents: hint.maxCents,
  };
}
