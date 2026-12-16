import type { MetadataRoute } from 'next';
import { fetchPublicProducts, fetchPublicSellers, SITE_URL } from '../lib/server-api';

export const dynamic = 'force-dynamic';

/** sitemap.xml dinâmico com todas as lojas aprovadas e seus produtos publicados (SPEC-WEB-001 + F3-WEB-01). */
export default async function sitemap(): Promise<MetadataRoute.Sitemap> {
  const sellers = await fetchPublicSellers();
  const catalogs = await Promise.all(sellers.map((s) => fetchPublicProducts(s.slug)));
  const now = new Date();
  const productEntries: MetadataRoute.Sitemap = catalogs.flatMap((cat) =>
    (cat?.products ?? []).map((product) => ({
      url: `${SITE_URL}/lojas/${cat!.sellerSlug}/produtos/${product.slug}`,
      lastModified: now,
      changeFrequency: 'hourly' as const,
      priority: 0.7,
    })),
  );

  return [
    {
      url: `${SITE_URL}/`,
      lastModified: now,
      changeFrequency: 'daily',
      priority: 1,
    },
    ...sellers.map((seller) => ({
      url: `${SITE_URL}/lojas/${seller.slug}`,
      lastModified: now,
      changeFrequency: 'hourly' as const,
      priority: 0.8,
    })),
    ...productEntries,
  ];
}
