import Link from 'next/link';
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
  type PublicCategoryNode,
} from '../../lib/server-api';
import { resolvePublicUrl } from '../../lib/seo';

export const dynamic = 'force-dynamic';

function flattenTopCategories(nodes: PublicCategoryNode[]): PublicCategoryNode[] {
  return nodes.filter((n) => !n.prohibited && !n.name.toLowerCase().includes('proibidos'));
}

export default async function ClassifiedsListPage({
  searchParams,
}: {
  searchParams: Promise<{ category?: string }>;
}) {
  const sp = await searchParams;
  const activeCategoryId = sp.category ?? '';
  const [categories, page] = await Promise.all([
    fetchClassifiedsCategories(),
    fetchPublicListings({ categoryId: activeCategoryId || undefined, page: 1, pageSize: 30 }),
  ]);

  const topCategories = flattenTopCategories(categories);

  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 5 } }}>
      <Stack direction={{ xs: 'column', sm: 'row' }} justifyContent="space-between" alignItems={{ sm: 'center' }} spacing={2} sx={{ mb: 3 }}>
        <Box>
          <Typography variant="h4" component="h1" fontWeight={800}>
            {t('classifieds.title')}
          </Typography>
          <Typography color="text.secondary">{t('classifieds.subtitle')}</Typography>
        </Box>
        <Button
          component={Link}
          href="/desapega/novo"
          variant="contained"
          data-testid="classifieds-new-btn"
        >
          {t('classifieds.newBtn')}
        </Button>
      </Stack>

      <Stack direction="row" spacing={1} useFlexGap flexWrap="wrap" sx={{ mb: 3 }}>
        <Chip
          component={Link}
          href="/desapega"
          clickable
          label={t('classifieds.allCategories')}
          color={!activeCategoryId ? 'primary' : 'default'}
          variant={!activeCategoryId ? 'filled' : 'outlined'}
        />
        {topCategories.map((cat) => (
          <Chip
            key={cat.id}
            component={Link}
            href={`/desapega?category=${encodeURIComponent(cat.id)}`}
            clickable
            label={cat.name}
            color={activeCategoryId === cat.id ? 'primary' : 'default'}
            variant={activeCategoryId === cat.id ? 'filled' : 'outlined'}
          />
        ))}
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
            const hasDrop = item.previousPriceCents != null && item.priceCents != null && item.priceCents < item.previousPriceCents;
            return (
              <Card key={item.id} variant="outlined" data-testid="classifieds-card" sx={{ overflow: 'hidden' }}>
                <CardActionArea component={Link} href={`/desapega/${item.slug}`}>
                  <Box
                    sx={{
                      width: '100%',
                      height: 168,
                      bgcolor: colors.surface.muted,
                      display: 'flex',
                      alignItems: 'center',
                      justifyContent: 'center',
                      overflow: 'hidden',
                    }}
                  >
                    {thumbSrc ? (
                      <Box
                        component="img"
                        src={thumbSrc}
                        alt={item.title}
                        sx={{ width: '100%', height: '100%', objectFit: 'cover', display: 'block' }}
                      />
                    ) : (
                      <Typography variant="caption" color="text.secondary">
                        {item.categoryName}
                      </Typography>
                    )}
                  </Box>
                  <CardContent>
                    <Stack spacing={0.75}>
                      <Typography variant="subtitle1" fontWeight={700} noWrap>
                        {item.title}
                      </Typography>
                      <Stack direction="row" spacing={1} alignItems="baseline">
                        <Typography variant="h6" fontWeight={800} color="primary">
                          {item.priceCents != null ? formatCents(item.priceCents) : t('classifieds.priceToAgree')}
                        </Typography>
                        {hasDrop && item.previousPriceCents != null && (
                          <Typography variant="caption" color="text.secondary" sx={{ textDecoration: 'line-through' }}>
                            {formatCents(item.previousPriceCents)}
                          </Typography>
                        )}
                      </Stack>
                      <Stack direction="row" spacing={0.5} flexWrap="wrap" useFlexGap>
                        <Chip size="small" label={t(`classifieds.condition.${item.condition}` as MessageKey)} variant="outlined" />
                        {hasDrop && <Chip size="small" color="success" label={t('classifieds.priceDroppedBadge')} />}
                        {item.acceptsTrade && <Chip size="small" color="secondary" label={t('classifieds.acceptsTrade')} />}
                      </Stack>
                      <Typography variant="caption" color="text.secondary" data-testid="classifieds-card-location">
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
    </Container>
  );
}
