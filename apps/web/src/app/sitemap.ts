import type { MetadataRoute } from 'next';
import {
  fetchClassifiedsCategories,
  fetchPublicListings,
  fetchPublicProducts,
  fetchPublicSellers,
  SITE_URL,
  type PublicCategoryNode,
} from '../lib/server-api';
import { slugifySegment } from '../lib/seo';

export const dynamic = 'force-dynamic';

function flattenAllowedClassifieds(nodes: PublicCategoryNode[]): PublicCategoryNode[] {
  return nodes
    .flatMap((n) => [n, ...(n.children ?? [])])
    .filter((n) => !n.prohibited && !n.name.toLowerCase().includes('proibidos'));
}

/** sitemap.xml dinâmico com lojas, produtos de varejo e Desapega (anúncios + categoria/cidade) — SPEC-WEB-001 + F3-WEB-01 + F4-WEB-01. */
export default async function sitemap(): Promise<MetadataRoute.Sitemap> {
  const [sellers, listingsPage, classifiedsCats] = await Promise.all([
    fetchPublicSellers(),
    fetchPublicListings({ page: 1, pageSize: 50 }),
    fetchClassifiedsCategories(),
  ]);
  const catalogs = await Promise.all(sellers.map((s) => fetchPublicProducts(s.slug)));
  const now = new Date();
  const base = SITE_URL.replace(/\/$/, '');

  const productEntries: MetadataRoute.Sitemap = catalogs.flatMap((cat) =>
    (cat?.products ?? []).map((product) => ({
      url: `${base}/lojas/${cat!.sellerSlug}/produtos/${product.slug}`,
      lastModified: now,
      changeFrequency: 'hourly' as const,
      priority: 0.7,
    })),
  );

  const listingEntries: MetadataRoute.Sitemap = listingsPage.items.map((item) => ({
    url: `${base}/desapega/${item.slug}`,
    lastModified: item.publishedAt ? new Date(item.publishedAt) : now,
    changeFrequency: 'hourly' as const,
    priority: 0.7,
  }));

  const citySlugs = Array.from(
    new Set([
      'cidade-exemplo',
      ...listingsPage.items.map((i) => slugifySegment(i.city)).filter(Boolean),
    ]),
  );
  const categoryEntries: MetadataRoute.Sitemap = citySlugs.flatMap((citySlug) =>
    flattenAllowedClassifieds(classifiedsCats).map((cat) => ({
      url: `${base}/desapega/cidade/${citySlug}/${slugifySegment(cat.slug || cat.name)}`,
      lastModified: now,
      changeFrequency: 'daily' as const,
      priority: 0.75,
    })),
  );

  return [
    {
      url: `${base}/`,
      lastModified: now,
      changeFrequency: 'daily',
      priority: 1,
    },
    {
      url: `${base}/desapega`,
      lastModified: now,
      changeFrequency: 'hourly',
      priority: 0.9,
    },
    ...sellers.map((seller) => ({
      url: `${base}/lojas/${seller.slug}`,
      lastModified: now,
      changeFrequency: 'hourly' as const,
      priority: 0.8,
    })),
    ...productEntries,
    ...categoryEntries,
    ...listingEntries,
  ];
}
