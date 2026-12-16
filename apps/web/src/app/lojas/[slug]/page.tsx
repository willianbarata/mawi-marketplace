import type { Metadata } from 'next';
import Link from 'next/link';
import { notFound } from 'next/navigation';
import Breadcrumbs from '@mui/material/Breadcrumbs';
import Container from '@mui/material/Container';
import Typography from '@mui/material/Typography';
import { t } from '@mawi-market/i18n';
import { buildBreadcrumbJsonLd, buildRestaurantJsonLd, primaryStoreImageUrl, safeJsonLd } from '../../../lib/seo';
import { fetchPublicMenu, fetchPublicProducts, fetchPublicReviews, fetchPublicSeller, PUBLIC_API_URL, SITE_URL } from '../../../lib/server-api';
import { StoreMenuClient } from './StoreMenuClient';

export const dynamic = 'force-dynamic';

export async function generateMetadata({ params }: { params: Promise<{ slug: string }> }): Promise<Metadata> {
  const { slug } = await params;
  const [seller, menu] = await Promise.all([fetchPublicSeller(slug), fetchPublicMenu(slug)]);
  if (!seller || !menu) {
    return {
      title: t('web.storeNotFound'),
      robots: { index: false, follow: false },
    };
  }

  const citySuffix = seller.city && seller.state ? ` em ${seller.city}/${seller.state}` : '';
  const location = seller.district && seller.city ? ` (${seller.district}, ${seller.city}/${seller.state})` : citySuffix;
  const title = t('web.storeMetaTitle', { name: seller.tradeName, city: citySuffix });
  const description = t('web.storeMetaDescription', { name: seller.tradeName, location });
  const canonical = `${SITE_URL}/lojas/${seller.slug}`;
  const image = primaryStoreImageUrl(PUBLIC_API_URL, seller, menu);

  return {
    title,
    description,
    alternates: { canonical },
    openGraph: {
      title,
      description,
      url: canonical,
      type: 'website',
      images: image ? [{ url: image, alt: seller.tradeName }] : undefined,
    },
    twitter: {
      card: image ? 'summary_large_image' : 'summary',
      title,
      description,
      images: image ? [image] : undefined,
    },
  };
}

/** Página pública SSR da loja (SPEC-WEB-001): SEO, JSON-LD Restaurant/Menu/Breadcrumb e pedido completo pela web. */
export default async function StorePage({ params }: { params: Promise<{ slug: string }> }) {
  const { slug } = await params;
  const [seller, menu, products, reviews] = await Promise.all([
    fetchPublicSeller(slug),
    fetchPublicMenu(slug),
    fetchPublicProducts(slug),
    fetchPublicReviews(slug),
  ]);

  if (!seller || !menu) {
    notFound();
  }

  const restaurantJsonLd = buildRestaurantJsonLd(SITE_URL, PUBLIC_API_URL, seller, menu, reviews);
  const breadcrumbJsonLd = buildBreadcrumbJsonLd(SITE_URL, seller);

  return (
    <Container maxWidth="md" sx={{ py: { xs: 2, md: 4 } }}>
      <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: safeJsonLd(restaurantJsonLd) }} />
      <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: safeJsonLd(breadcrumbJsonLd) }} />
      <Breadcrumbs aria-label="Navegação" sx={{ mb: 1.5 }}>
        <Link href="/">{t('web.breadcrumbHome')}</Link>
        <Link href="/#lojas">{t('web.breadcrumbStores')}</Link>
        <Typography color="text.primary" variant="body2">
          {seller.tradeName}
        </Typography>
      </Breadcrumbs>
      <StoreMenuClient seller={seller} initialMenu={menu} initialProducts={products} initialReviews={reviews} />
    </Container>
  );
}
