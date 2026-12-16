import type { Metadata } from 'next';
import Link from 'next/link';
import { notFound } from 'next/navigation';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Divider from '@mui/material/Divider';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { fetchPublicListing, PUBLIC_API_URL, SITE_URL } from '../../../lib/server-api';
import { buildListingBreadcrumbJsonLd, buildListingJsonLd, resolvePublicUrl, safeJsonLd } from '../../../lib/seo';
import { FavoriteListingButton } from './FavoriteListingButton';
import { ReportListingBox } from './ReportListingBox';
import { StartChatButton } from './StartChatButton';

export const dynamic = 'force-dynamic';

export async function generateMetadata({
  params,
}: {
  params: Promise<{ slug: string }>;
}): Promise<Metadata> {
  const { slug } = await params;
  const listing = await fetchPublicListing(slug);
  if (!listing) {
    return { title: t('classifieds.nav') };
  }
  const priceText = listing.priceCents != null ? ` — ${formatCents(listing.priceCents)}` : '';
  const title = `${listing.title}${priceText} · ${t('classifieds.nav')} · ${t('app.name')}`;
  const description = `${listing.district}, ${listing.city}/${listing.state}. ${listing.description.slice(0, 150)}`;
  const canonical = `${SITE_URL.replace(/\/$/, '')}/desapega/${listing.slug}`;
  const ogImage = resolvePublicUrl(PUBLIC_API_URL, listing.photos[0]?.url);
  return {
    title,
    description,
    alternates: { canonical },
    openGraph: {
      title,
      description,
      url: canonical,
      type: 'website',
      images: ogImage ? [{ url: ogImage, alt: listing.title }] : undefined,
    },
    twitter: {
      card: ogImage ? 'summary_large_image' : 'summary',
      title,
      description,
    },
  };
}

export default async function PublicListingDetailPage({
  params,
}: {
  params: Promise<{ slug: string }>;
}) {
  const { slug } = await params;
  const listing = await fetchPublicListing(slug);
  if (!listing) {
    notFound();
  }

  const hasDrop =
    listing.previousPriceCents != null &&
    listing.priceCents != null &&
    listing.priceCents < listing.previousPriceCents;
  const attributeEntries = Object.entries(listing.attributes ?? {});
  const coverPhoto = listing.photos[0];
  const listingJsonLd = buildListingJsonLd(SITE_URL, PUBLIC_API_URL, listing);
  const breadcrumbJsonLd = buildListingBreadcrumbJsonLd(SITE_URL, listing);

  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 5 } }}>
      <script
        type="application/ld+json"
        dangerouslySetInnerHTML={{ __html: safeJsonLd(listingJsonLd) }}
      />
      <script
        type="application/ld+json"
        dangerouslySetInnerHTML={{ __html: safeJsonLd(breadcrumbJsonLd) }}
      />
      <Stack spacing={3}>
        <Box>
          <Button component={Link} href="/desapega" size="small">
            ← {t('classifieds.backToList')}
          </Button>
        </Box>

        {coverPhoto && (
          <Stack spacing={1.5}>
            <Box
              component="img"
              src={resolvePublicUrl(PUBLIC_API_URL, coverPhoto.url) ?? ''}
              alt={listing.title}
              data-testid="listing-detail-cover"
              sx={{
                width: '100%',
                maxHeight: 420,
                objectFit: 'cover',
                borderRadius: 2,
                bgcolor: colors.surface.muted,
                border: 1,
                borderColor: colors.surface.border,
              }}
            />
            {listing.photos.length > 1 && (
              <Stack direction="row" spacing={1} sx={{ overflowX: 'auto', pb: 0.5 }}>
                {listing.photos.map((photo) => (
                  <Box
                    key={photo.id}
                    component="img"
                    src={resolvePublicUrl(PUBLIC_API_URL, photo.thumbUrl) ?? ''}
                    alt={listing.title}
                    sx={{
                      width: 84,
                      height: 84,
                      objectFit: 'cover',
                      borderRadius: 1.5,
                      border: 1,
                      borderColor: colors.surface.border,
                      flexShrink: 0,
                    }}
                  />
                ))}
              </Stack>
            )}
          </Stack>
        )}

        <Card variant="outlined">
          <CardContent>
            <Stack spacing={2}>
              <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                {listing.isHighlighted && (
                  <Chip size="small" color="warning" label={t('ads.highlightBadge')} data-testid="listing-detail-highlight-badge" />
                )}
                <Chip size="small" label={listing.categoryName} variant="outlined" />
                <Chip
                  size="small"
                  label={t(`classifieds.condition.${listing.condition}` as MessageKey)}
                  variant="outlined"
                />
                {listing.acceptsTrade && <Chip size="small" color="secondary" label={t('classifieds.acceptsTrade')} />}
                {hasDrop && <Chip size="small" color="success" label={t('classifieds.priceDroppedBadge')} />}
              </Stack>

              <Typography variant="h4" component="h1" fontWeight={800} data-testid="listing-detail-title">
                {listing.title}
              </Typography>

              <Stack direction="row" spacing={1.5} alignItems="baseline">
                <Typography variant="h4" fontWeight={800} color="primary" data-testid="listing-detail-price">
                  {listing.priceCents != null ? formatCents(listing.priceCents) : t('classifieds.priceToAgree')}
                </Typography>
                {hasDrop && listing.previousPriceCents != null && (
                  <Typography
                    variant="h6"
                    color="text.secondary"
                    sx={{ textDecoration: 'line-through' }}
                    data-testid="listing-detail-previous-price"
                  >
                    {formatCents(listing.previousPriceCents)}
                  </Typography>
                )}
              </Stack>

              <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                <Typography variant="body1" fontWeight={600} data-testid="listing-detail-location">
                  {`${listing.district} · ${listing.city}/${listing.state}`}
                </Typography>
                <Typography variant="body2" color="text.secondary">
                  ·{' '}
                  {t('classifieds.sellerLabel', {
                    name: listing.sellerFirstName ?? t('classifieds.sellerAnonymous'),
                  })}
                </Typography>
                {listing.sellerVerifiedV1 && (
                  <Chip size="small" color="success" label={t('classifieds.verifiedBadge')} />
                )}
                {listing.sellerIsProfessional && (
                  <Chip size="small" color="primary" label={t('ads.proBadge')} data-testid="listing-detail-pro-badge" />
                )}
              </Stack>

              <Alert severity="info" variant="outlined" data-testid="listing-privacy-note">
                {t('classifieds.locationPrivacyNote')}
              </Alert>

              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} alignItems={{ sm: 'flex-start' }}>
                <StartChatButton listingId={listing.id} slug={listing.slug} />
                <FavoriteListingButton listingId={listing.id} slug={listing.slug} />
              </Stack>

              <Divider />

              <Box>
                <Typography variant="subtitle1" fontWeight={700} sx={{ mb: 0.75 }}>
                  {t('classifieds.descriptionTitle')}
                </Typography>
                <Typography variant="body1" sx={{ whiteSpace: 'pre-line' }}>
                  {listing.description}
                </Typography>
              </Box>

              {attributeEntries.length > 0 && (
                <>
                  <Divider />
                  <Box>
                    <Typography variant="subtitle1" fontWeight={700} sx={{ mb: 1 }}>
                      {t('classifieds.attributesTitle')}
                    </Typography>
                    <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                      {attributeEntries.map(([k, v]) => (
                        <Chip key={k} label={`${k}: ${v}`} variant="outlined" />
                      ))}
                    </Stack>
                  </Box>
                </>
              )}

              <Divider />
              <ReportListingBox listingId={listing.id} slug={listing.slug} />
            </Stack>
          </CardContent>
        </Card>
      </Stack>
    </Container>
  );
}
