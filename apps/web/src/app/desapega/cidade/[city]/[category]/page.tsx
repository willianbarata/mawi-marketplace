import type { Metadata } from 'next';
import Link from 'next/link';
import { notFound } from 'next/navigation';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardActionArea from '@mui/material/CardActionArea';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import {
  fetchClassifiedsCategories,
  fetchPublicListings,
  PUBLIC_API_URL,
  SITE_URL,
  type PublicCategoryNode,
} from '../../../../../lib/server-api';
import {
  buildClassifiedsCategoryBreadcrumbJsonLd,
  buildClassifiedsItemListJsonLd,
  resolvePublicUrl,
  safeJsonLd,
  slugifySegment,
} from '../../../../../lib/seo';

export const dynamic = 'force-dynamic';

function flattenCategories(nodes: PublicCategoryNode[]): PublicCategoryNode[] {
  return nodes
    .flatMap((n) => [n, ...(n.children ?? [])])
    .filter((n) => !n.prohibited && !n.name.toLowerCase().includes('proibidos'));
}

function cityDisplayName(citySlug: string): string {
  if (citySlug === 'cidade-exemplo') return 'Cidade Exemplo';
  return citySlug
    .split('-')
    .filter(Boolean)
    .map((part) => part.charAt(0).toUpperCase() + part.slice(1))
    .join(' ');
}

export async function generateMetadata({
  params,
}: {
  params: Promise<{ city: string; category: string }>;
}): Promise<Metadata> {
  const { city, category } = await params;
  const allCats = flattenCategories(await fetchClassifiedsCategories());
  const found = allCats.find((c) => slugifySegment(c.slug) === category || slugifySegment(c.name) === category);
  if (!found) {
    return { title: t('classifieds.nav') };
  }

  const cityName = cityDisplayName(city);
  const title = t('classifiedsSeo.cityCategoryTitle', { category: found.name, city: cityName });
  const description = t('classifiedsSeo.cityCategoryDesc', { category: found.name, city: cityName });
  const canonical = `${SITE_URL.replace(/\/$/, '')}/desapega/cidade/${city}/${category}`;
  return {
    title,
    description,
    alternates: { canonical },
    openGraph: { title, description, url: canonical, type: 'website' },
  };
}

export default async function ClassifiedsCityCategoryPage({
  params,
}: {
  params: Promise<{ city: string; category: string }>;
}) {
  const { city, category } = await params;
  const rawTree = await fetchClassifiedsCategories();
  const allCats = flattenCategories(rawTree);
  const found = allCats.find((c) => slugifySegment(c.slug) === category || slugifySegment(c.name) === category);
  if (!found) {
    notFound();
  }

  const cityName = cityDisplayName(city);
  const page = await fetchPublicListings({ city: cityName, categoryId: found.id, page: 1, pageSize: 30 });

  const breadcrumbJsonLd = buildClassifiedsCategoryBreadcrumbJsonLd(SITE_URL, cityName, found.name, city, category);
  const itemListJsonLd = buildClassifiedsItemListJsonLd(SITE_URL, cityName, found.name, page.items);

  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 5 } }}>
      <script
        type="application/ld+json"
        dangerouslySetInnerHTML={{ __html: safeJsonLd(breadcrumbJsonLd) }}
      />
      <script
        type="application/ld+json"
        dangerouslySetInnerHTML={{ __html: safeJsonLd(itemListJsonLd) }}
      />

      <Stack spacing={3}>
        <Box>
          <Button component={Link} href="/desapega" size="small" sx={{ mb: 1 }}>
            ← {t('classifieds.backToList')}
          </Button>
          <Typography variant="h4" component="h1" fontWeight={800} data-testid="city-category-heading">
            {t('classifiedsSeo.cityCategoryHeading', { category: found.name, city: cityName })}
          </Typography>
          <Typography color="text.secondary">
            {t('classifiedsSeo.cityCategorySubtitle', { count: String(page.totalCount), city: cityName })}
          </Typography>
        </Box>

        <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
          <Button
            component={Link}
            href={`/desapega?category=${encodeURIComponent(found.id)}`}
            variant="outlined"
            size="small"
          >
            {t('classifiedsSeo.seeAllInSearch')}
          </Button>
          <Button component={Link} href="/desapega/novo" variant="contained" size="small">
            {t('classifieds.newBtn')}
          </Button>
        </Stack>

        {page.items.length === 0 ? (
          <Card variant="outlined">
            <CardContent>
              <Typography color="text.secondary">{t('classifieds.empty')}</Typography>
            </CardContent>
          </Card>
        ) : (
          <Box
            sx={{
              display: 'grid',
              gridTemplateColumns: { xs: '1fr', sm: 'repeat(2, 1fr)', md: 'repeat(3, 1fr)' },
              gap: 2,
            }}
          >
            {page.items.map((item) => {
              const thumbSrc = resolvePublicUrl(PUBLIC_API_URL, item.coverThumbUrl);
              return (
                <Card key={item.id} variant="outlined" data-testid="city-category-card" sx={{ overflow: 'hidden' }}>
                  <CardActionArea component={Link} href={`/desapega/${item.slug}`}>
                    <Box
                      sx={{
                        width: '100%',
                        height: 160,
                        bgcolor: colors.surface.muted,
                        overflow: 'hidden',
                      }}
                    >
                      {thumbSrc && (
                        <Box
                          component="img"
                          src={thumbSrc}
                          alt={item.title}
                          sx={{ width: '100%', height: '100%', objectFit: 'cover', display: 'block' }}
                        />
                      )}
                    </Box>
                    <CardContent>
                      <Stack spacing={0.75}>
                        <Typography variant="subtitle1" fontWeight={700} noWrap>
                          {item.title}
                        </Typography>
                        <Typography variant="h6" fontWeight={800} color="primary">
                          {item.priceCents != null ? formatCents(item.priceCents) : t('classifieds.priceToAgree')}
                        </Typography>
                        <Stack direction="row" spacing={0.5} flexWrap="wrap" useFlexGap>
                          {item.isHighlighted && (
                            <Chip size="small" color="warning" label={t('ads.highlightBadge')} />
                          )}
                          <Chip
                            size="small"
                            label={t(`classifieds.condition.${item.condition}` as MessageKey)}
                            variant="outlined"
                          />
                        </Stack>
                        <Typography variant="caption" color="text.secondary">
                          {`${item.district} · ${item.city}/${item.state}`}
                        </Typography>
                      </Stack>
                    </CardContent>
                  </CardActionArea>
                </Card>
              );
            })}
          </Box>
        )}
      </Stack>
    </Container>
  );
}
