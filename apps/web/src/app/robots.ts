import type { MetadataRoute } from 'next';
import { SITE_URL } from '../lib/server-api';

/** robots.txt (SPEC-WEB-001 RN-WEB-04, CA-WEB-03): libera páginas públicas e bloqueia rotas autenticadas. */
export default function robots(): MetadataRoute.Robots {
  return {
    rules: [
      {
        userAgent: '*',
        allow: ['/', '/lojas/'],
        disallow: ['/sacola', '/pedidos', '/entrar'],
      },
    ],
    sitemap: `${SITE_URL}/sitemap.xml`,
  };
}
