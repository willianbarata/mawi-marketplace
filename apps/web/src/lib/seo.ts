import type { PublicMenuData, PublicProduct, PublicReviewsData, PublicSellerDetail } from './server-api';

/** Serializa JSON-LD neutralizando '<' para evitar fechamento prematuro de <script>. */
export function safeJsonLd(data: unknown): string {
  return JSON.stringify(data).replace(/</g, '\\u003c');
}

/** Valida caminho de retorno após login (bloqueia open redirect). */
export function safeNextPath(raw: string | null | undefined): string {
  if (!raw) return '/';
  const trimmed = raw.trim();
  if (!trimmed.startsWith('/') || trimmed.startsWith('//')) return '/';
  return trimmed;
}

export function resolvePublicUrl(apiPublicUrl: string, path: string | null | undefined): string | undefined {
  if (!path) return undefined;
  return path.startsWith('http') ? path : `${apiPublicUrl.replace(/\/$/, '')}${path}`;
}

export function firstMenuPhotoUrl(apiPublicUrl: string, menu: PublicMenuData | null): string | undefined {
  const photo = menu?.sections.flatMap((s) => s.items).find((i) => i.photos.length > 0)?.photos[0];
  return resolvePublicUrl(apiPublicUrl, photo?.url);
}

/** Imagem principal para Open Graph e JSON-LD (RN-SEL3-06): capa > logo > primeira foto do cardápio. */
export function primaryStoreImageUrl(apiPublicUrl: string, seller: PublicSellerDetail, menu: PublicMenuData | null): string | undefined {
  return resolvePublicUrl(apiPublicUrl, seller.coverUrl ?? seller.logoUrl) ?? firstMenuPhotoUrl(apiPublicUrl, menu);
}

export function buildRestaurantJsonLd(
  siteUrl: string,
  apiPublicUrl: string,
  seller: PublicSellerDetail,
  menu: PublicMenuData | null,
  reviews: PublicReviewsData | null,
): Record<string, unknown> {
  const base = siteUrl.replace(/\/$/, '');
  const image = primaryStoreImageUrl(apiPublicUrl, seller, menu);
  const logo = resolvePublicUrl(apiPublicUrl, seller.logoUrl);

  const json: Record<string, unknown> = {
    '@context': 'https://schema.org',
    '@type': 'Restaurant',
    name: seller.tradeName,
    legalName: seller.legalName,
    taxID: seller.cnpj,
    url: `${base}/lojas/${seller.slug}`,
  };

  if (seller.publicPhone) {
    json.telephone = seller.publicPhone;
  }

  if (logo) {
    json.logo = logo;
  }

  if (image) {
    json.image = image;
  }

  if (seller.city || seller.state || seller.district) {
    json.address = {
      '@type': 'PostalAddress',
      streetAddress: seller.district ?? undefined,
      addressLocality: seller.city ?? undefined,
      addressRegion: seller.state ?? undefined,
      addressCountry: 'BR',
    };
  }

  if (reviews && !reviews.summary.isNew && reviews.summary.average != null && reviews.summary.reviewCount >= 5) {
    json.aggregateRating = {
      '@type': 'AggregateRating',
      ratingValue: Number(reviews.summary.average.toFixed(1)),
      reviewCount: reviews.summary.reviewCount,
      bestRating: 5,
      worstRating: 1,
    };
  }

  if (menu && menu.sections.length > 0) {
    json.hasMenu = {
      '@type': 'Menu',
      name: `Cardápio de ${seller.tradeName}`,
      hasMenuSection: menu.sections.map((section) => ({
        '@type': 'MenuSection',
        name: section.name,
        hasMenuItem: section.items.map((item) => ({
          '@type': 'MenuItem',
          name: item.name,
          description: item.description ?? undefined,
          offers: {
            '@type': 'Offer',
            price: (item.priceCents / 100).toFixed(2),
            priceCurrency: 'BRL',
            availability: item.available && !item.soldOut ? 'https://schema.org/InStock' : 'https://schema.org/OutOfStock',
          },
        })),
      })),
    };
  }

  return json;
}

export function buildBreadcrumbJsonLd(siteUrl: string, seller: PublicSellerDetail): Record<string, unknown> {
  const base = siteUrl.replace(/\/$/, '');
  return {
    '@context': 'https://schema.org',
    '@type': 'BreadcrumbList',
    itemListElement: [
      { '@type': 'ListItem', position: 1, name: 'Início', item: `${base}/` },
      { '@type': 'ListItem', position: 2, name: 'Lojas', item: `${base}/#lojas` },
      { '@type': 'ListItem', position: 3, name: seller.tradeName, item: `${base}/lojas/${seller.slug}` },
    ],
  };
}

/** Dados estruturados Schema.org Product para páginas SSR de produto de varejo (F3-WEB-01). */
export function buildProductJsonLd(
  siteUrl: string,
  apiPublicUrl: string,
  seller: PublicSellerDetail,
  product: PublicProduct,
  reviews: PublicReviewsData | null,
): Record<string, unknown> {
  const base = siteUrl.replace(/\/$/, '');
  const url = `${base}/lojas/${seller.slug}/produtos/${product.slug}`;
  const images = product.photos
    .map((p) => resolvePublicUrl(apiPublicUrl, p.url))
    .filter((u): u is string => Boolean(u));
  const fallbackImage = resolvePublicUrl(apiPublicUrl, seller.logoUrl ?? seller.coverUrl);

  const offers = product.variants.map((v) => ({
    '@type': 'Offer',
    url,
    sku: v.sku,
    price: (v.priceCents / 100).toFixed(2),
    priceCurrency: 'BRL',
    availability: v.available && !v.soldOut ? 'https://schema.org/InStock' : 'https://schema.org/OutOfStock',
    seller: {
      '@type': 'Organization',
      name: seller.tradeName,
      url: `${base}/lojas/${seller.slug}`,
    },
  }));

  const json: Record<string, unknown> = {
    '@context': 'https://schema.org',
    '@type': 'Product',
    name: product.name,
    url,
    sku: product.variants[0]?.sku ?? product.id,
    offers: offers.length === 1 ? offers[0] : offers,
  };

  if (product.description) {
    json.description = product.description;
  }

  if (product.brand) {
    json.brand = { '@type': 'Brand', name: product.brand };
  }

  if (images.length > 0) {
    json.image = images;
  } else if (fallbackImage) {
    json.image = [fallbackImage];
  }

  if (reviews && !reviews.summary.isNew && reviews.summary.average != null && reviews.summary.reviewCount >= 5) {
    json.aggregateRating = {
      '@type': 'AggregateRating',
      ratingValue: Number(reviews.summary.average.toFixed(1)),
      reviewCount: reviews.summary.reviewCount,
      bestRating: 5,
      worstRating: 1,
    };
  }

  return json;
}

export function buildProductBreadcrumbJsonLd(
  siteUrl: string,
  seller: PublicSellerDetail,
  product: PublicProduct,
): Record<string, unknown> {
  const base = siteUrl.replace(/\/$/, '');
  return {
    '@context': 'https://schema.org',
    '@type': 'BreadcrumbList',
    itemListElement: [
      { '@type': 'ListItem', position: 1, name: 'Início', item: `${base}/` },
      { '@type': 'ListItem', position: 2, name: 'Lojas', item: `${base}/#lojas` },
      { '@type': 'ListItem', position: 3, name: seller.tradeName, item: `${base}/lojas/${seller.slug}` },
      { '@type': 'ListItem', position: 4, name: product.name, item: `${base}/lojas/${seller.slug}/produtos/${product.slug}` },
    ],
  };
}
