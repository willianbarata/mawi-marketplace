import type { MetadataRoute } from 'next';
import { fetchPublicSellers, SITE_URL } from '../lib/server-api';

export const dynamic = 'force-dynamic';

/** sitemap.xml dinâmico com todas as lojas aprovadas em cidades abertas (SPEC-WEB-001 RN-WEB-04, CA-WEB-03). */
export default async function sitemap(): Promise<MetadataRoute.Sitemap> {
  const sellers = await fetchPublicSellers();
  const now = new Date();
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
  ];
}
