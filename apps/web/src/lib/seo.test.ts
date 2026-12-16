import { describe, expect, it } from 'vitest';
import {
  buildBreadcrumbJsonLd,
  buildProductBreadcrumbJsonLd,
  buildProductJsonLd,
  buildRestaurantJsonLd,
  safeJsonLd,
  safeNextPath,
} from './seo';
import type { PublicMenuData, PublicProduct, PublicReviewsData, PublicSellerDetail } from './server-api';

const seller: PublicSellerDetail = {
  slug: 'pizzaria-forno-da-praca-11e001',
  tradeName: 'Pizzaria Forno da Praça',
  legalName: 'Forno da Praça Alimentos LTDA',
  cnpj: '11.222.333/0001-81',
  publicPhone: '(14) 99999-0000',
  district: 'Centro',
  city: 'Cidade Exemplo',
  state: 'SP',
  status: { state: 'open', until: null },
};

const menu: PublicMenuData = {
  sellerSlug: seller.slug,
  tradeName: seller.tradeName,
  status: seller.status,
  sections: [
    {
      id: 'sec-1',
      name: 'Pizzas',
      items: [
        {
          id: 'item-1',
          name: 'Calabresa',
          description: 'Mussarela e calabresa',
          priceCents: 5990,
          soldOut: false,
          available: true,
          allowsHalfAndHalf: true,
          availableFrom: null,
          availableTo: null,
          sizes: [{ id: 'sz-1', name: 'Grande', priceCents: 5990 }],
          optionGroups: [],
          photos: [{ id: 'p-1', url: '/api/v1/files/public/pizza.jpg', thumbUrl: '/api/v1/files/public/pizza-t.jpg' }],
        },
      ],
    },
  ],
};

describe('SPEC-WEB-001 SEO builders', () => {
  it('RN_WEB_01_gera_JSON_LD_Restaurant_Menu_Breadcrumb_e_AggregateRating', () => {
    const reviews: PublicReviewsData = {
      summary: { average: 4.8, reviewCount: 12, isNew: false },
      items: [],
      page: 1,
      pageSize: 10,
      total: 12,
    };

    const json = buildRestaurantJsonLd('https://mawi.app', 'https://api.mawi.app', seller, menu, reviews);
    expect(json['@type']).toBe('Restaurant');
    expect(json.name).toBe('Pizzaria Forno da Praça');
    expect(json.taxID).toBe('11.222.333/0001-81');
    expect(json.image).toBe('https://api.mawi.app/api/v1/files/public/pizza.jpg');
    expect(json.aggregateRating).toEqual({
      '@type': 'AggregateRating',
      ratingValue: 4.8,
      reviewCount: 12,
      bestRating: 5,
      worstRating: 1,
    });

    const hasMenu = json.hasMenu as { '@type': string; hasMenuSection: { hasMenuItem: { offers: { price: string; priceCurrency: string } }[] }[] };
    expect(hasMenu['@type']).toBe('Menu');
    expect(hasMenu.hasMenuSection[0]!.hasMenuItem[0]!.offers.price).toBe('59.90');
    expect(hasMenu.hasMenuSection[0]!.hasMenuItem[0]!.offers.priceCurrency).toBe('BRL');

    const crumb = buildBreadcrumbJsonLd('https://mawi.app', seller);
    expect(crumb['@type']).toBe('BreadcrumbList');
  });

  it('omite_AggregateRating_quando_loja_e_Nova_e_escapa_XSS_no_JSON_LD', () => {
    const newReviews: PublicReviewsData = {
      summary: { average: null, reviewCount: 2, isNew: true },
      items: [],
      page: 1,
      pageSize: 10,
      total: 2,
    };
    const json = buildRestaurantJsonLd('https://mawi.app', 'https://api.mawi.app', seller, menu, newReviews);
    expect(json.aggregateRating).toBeUndefined();

    const serialized = safeJsonLd({ text: '</script><script>alert(1)</script>' });
    expect(serialized).not.toContain('</script>');
    expect(serialized).toContain('\\u003c/script>');
  });

  it('safeNextPath_bloqueia_open_redirect', () => {
    expect(safeNextPath('/lojas/pizzaria')).toBe('/lojas/pizzaria');
    expect(safeNextPath('https://evil.example')).toBe('/');
    expect(safeNextPath('//evil.example/path')).toBe('/');
    expect(safeNextPath(null)).toBe('/');
  });

  it('RN_SEL3_06_prioriza_capa_e_logo_em_JSON_LD_Restaurant', () => {
    const branded: PublicSellerDetail = {
      ...seller,
      logoUrl: '/api/v1/files/public/sellers/1/logo/a.png',
      coverUrl: '/api/v1/files/public/sellers/1/cover/b.png',
    };
    const json = buildRestaurantJsonLd('https://mawi.app', 'https://api.mawi.app', branded, menu, null);
    expect(json.logo).toBe('https://api.mawi.app/api/v1/files/public/sellers/1/logo/a.png');
    expect(json.image).toBe('https://api.mawi.app/api/v1/files/public/sellers/1/cover/b.png');

    const onlyLogo: PublicSellerDetail = {
      ...seller,
      logoUrl: '/api/v1/files/public/sellers/1/logo/a.png',
      coverUrl: null,
    };
    const jsonLogo = buildRestaurantJsonLd('https://mawi.app', 'https://api.mawi.app', onlyLogo, menu, null);
    expect(jsonLogo.image).toBe('https://api.mawi.app/api/v1/files/public/sellers/1/logo/a.png');
  });

  it('F3_WEB_01_gera_JSON_LD_Product_e_Breadcrumb_para_produto_de_varejo', () => {
    const product: PublicProduct = {
      id: 'prod-1',
      categoryId: 'cat-1',
      name: 'Ventilador de mesa 30 cm',
      slug: 'ventilador-de-mesa-30-cm',
      description: '3 velocidades silencioso',
      brand: 'Ventilar',
      weightGrams: 1800,
      widthCm: 32,
      heightCm: 40,
      lengthCm: 25,
      attributes: { voltagem: '110V' },
      photos: [{ id: 'ph-1', url: '/api/v1/files/public/vent.jpg', thumbUrl: '/api/v1/files/public/vent_t.jpg' }],
      minPriceCents: 14990,
      available: true,
      soldOut: false,
      variants: [
        {
          id: 'var-1',
          sku: 'VENT-30-110',
          name: '110V Preto',
          options: { voltagem: '110V' },
          priceCents: 14990,
          compareAtPriceCents: 17990,
          availableStock: 6,
          available: true,
          soldOut: false,
        },
      ],
    };

    const json = buildProductJsonLd('https://mawi.app', 'https://api.mawi.app', seller, product, null);
    expect(json['@type']).toBe('Product');
    expect(json.name).toBe('Ventilador de mesa 30 cm');
    expect(json.sku).toBe('VENT-30-110');
    expect(json.brand).toEqual({ '@type': 'Brand', name: 'Ventilar' });
    expect(json.offers).toEqual({
      '@type': 'Offer',
      url: `https://mawi.app/lojas/${seller.slug}/produtos/${product.slug}`,
      sku: 'VENT-30-110',
      price: '149.90',
      priceCurrency: 'BRL',
      availability: 'https://schema.org/InStock',
      seller: {
        '@type': 'Organization',
        name: seller.tradeName,
        url: `https://mawi.app/lojas/${seller.slug}`,
      },
    });

    const crumb = buildProductBreadcrumbJsonLd('https://mawi.app', seller, product);
    expect(crumb['@type']).toBe('BreadcrumbList');
    expect((crumb.itemListElement as unknown[]).length).toBe(4);
  });
});
