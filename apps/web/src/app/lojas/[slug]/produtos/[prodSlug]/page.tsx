import type { Metadata } from 'next';
import Link from 'next/link';
import { notFound } from 'next/navigation';
import Breadcrumbs from '@mui/material/Breadcrumbs';
import Container from '@mui/material/Container';
import Typography from '@mui/material/Typography';
import { t } from '@mawi-market/i18n';
import {
  buildProductBreadcrumbJsonLd,
  buildProductJsonLd,
  resolvePublicUrl,
  safeJsonLd,
} from '../../../../../lib/seo';
import {
  fetchPublicProducts,
  fetchPublicReviews,
  fetchPublicSeller,
  PUBLIC_API_URL,
  SITE_URL,
} from '../../../../../lib/server-api';
import { ProductDetailClient } from './ProductDetailClient';

export const dynamic = 'force-dynamic';

export async function generateMetadata({
  params,
}: {
  params: Promise<{ slug: string; prodSlug: string }>;
}): Promise<Metadata> {
  const { slug, prodSlug } = await params;
  const [seller, catalog] = await Promise.all([fetchPublicSeller(slug), fetchPublicProducts(slug)]);
  const product = catalog?.products.find((p) => p.slug === prodSlug);
  if (!seller || !product) {
    return {
      title: t('market.productNotFound'),
      robots: { index: false, follow: false },
    };
  }

  const citySuffix = seller.city && seller.state ? ` em ${seller.city}/${seller.state}` : '';
  const location = seller.district && seller.city ? ` (${seller.district}, ${seller.city}/${seller.state})` : citySuffix;
  const title = t('market.productMetaTitle', { name: product.name, store: seller.tradeName, city: citySuffix });
  const description = product.description?.trim()
    ? product.description.trim().slice(0, 160)
    : t('market.productMetaDescription', { name: product.name, store: seller.tradeName, location });
  const canonical = `${SITE_URL}/lojas/${seller.slug}/produtos/${product.slug}`;
  const image =
    resolvePublicUrl(PUBLIC_API_URL, product.photos[0]?.url) ??
    resolvePublicUrl(PUBLIC_API_URL, seller.logoUrl ?? seller.coverUrl);

  return {
    title,
    description,
    alternates: { canonical },
    openGraph: {
      title,
      description,
      url: canonical,
      type: 'website',
      images: image ? [{ url: image, alt: product.name }] : undefined,
    },
    twitter: {
      card: image ? 'summary_large_image' : 'summary',
      title,
      description,
      images: image ? [image] : undefined,
    },
  };
}

/** Página pública SSR de produto de varejo (F3-WEB-01): SEO, JSON-LD Product/Breadcrumb e sacola de Lojas. */
export default async function ProductPage({
  params,
}: {
  params: Promise<{ slug: string; prodSlug: string }>;
}) {
  const { slug, prodSlug } = await params;
  const [seller, catalog, reviews] = await Promise.all([
    fetchPublicSeller(slug),
    fetchPublicProducts(slug),
    fetchPublicReviews(slug),
  ]);

  const product = catalog?.products.find((p) => p.slug === prodSlug);
  if (!seller || !catalog || !product) {
    notFound();
  }

  const productJsonLd = buildProductJsonLd(SITE_URL, PUBLIC_API_URL, seller, product, reviews);
  const breadcrumbJsonLd = buildProductBreadcrumbJsonLd(SITE_URL, seller, product);

  return (
    <Container maxWidth="md" sx={{ py: { xs: 2, md: 4 } }}>
      <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: safeJsonLd(productJsonLd) }} />
      <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: safeJsonLd(breadcrumbJsonLd) }} />
      <Breadcrumbs aria-label="Navegação" sx={{ mb: 2 }}>
        <Link href="/">{t('web.breadcrumbHome')}</Link>
        <Link href="/#lojas">{t('web.breadcrumbStores')}</Link>
        <Link href={`/lojas/${seller.slug}`}>{seller.tradeName}</Link>
        <Typography color="text.primary" variant="body2">
          {product.name}
        </Typography>
      </Breadcrumbs>
      <ProductDetailClient seller={seller} product={product} storeOpen={catalog.status.state === 'open'} />
    </Container>
  );
}
