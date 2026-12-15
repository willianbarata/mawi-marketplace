'use client';

import { use } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Divider from '@mui/material/Divider';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useQuery } from '@tanstack/react-query';
import { apiUrl } from '@mawi-market/api-client';
import {
  getGetPublicMenuQueryKey,
  getListPublicStoreReviewsQueryKey,
  getPublicMenu,
  listPublicStoreReviews,
  type PublicItemDto,
  type PublicMenuDto,
  type PublicStoreReviewsDto,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';
import { PriceTag } from '@mawi-market/ui';

const brl = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });

/** Página pública da loja com o cardápio (SPEC-CAT-001 §6.6: visual na F1, compra na F2). */
export default function StorePage({ params }: { params: Promise<{ slug: string }> }) {
  const { slug } = use(params);
  const menu = useQuery({
    queryKey: getGetPublicMenuQueryKey(slug),
    queryFn: async () => (await getPublicMenu(slug)).data as PublicMenuDto,
    retry: false,
    refetchInterval: 15_000,
  });
  const reviews = useQuery({
    queryKey: getListPublicStoreReviewsQueryKey(slug, { page: 1, pageSize: 10 }),
    queryFn: async () => {
      const r = await listPublicStoreReviews(slug, { page: 1, pageSize: 10 });
      return r.status === 200 ? (r.data as PublicStoreReviewsDto) : undefined;
    },
    retry: false,
  });

  return (
    <Container maxWidth="md" sx={{ py: { xs: 2, md: 4 } }}>
      {menu.isError && <Alert severity="warning">{t('catalog.public.notFound')}</Alert>}
      {menu.data && (
        <Stack spacing={2}>
          <Typography variant="h4" component="h1" fontWeight={800}>
            {menu.data.tradeName}
          </Typography>
          <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
            <Chip
              label={t(`storeStatus.${menu.data.status.state}` as MessageKey)}
              color={menu.data.status.state === 'open' ? 'success' : 'default'}
              data-testid="store-status"
            />
            {reviews.data && (
              <Chip
                variant="outlined"
                data-testid="store-rating"
                label={
                  reviews.data.summary.isNew || reviews.data.summary.average == null
                    ? t('reviews.newStore')
                    : t('reviews.ratingSummary', {
                        average: reviews.data.summary.average.toFixed(1).replace('.', ','),
                        count: reviews.data.summary.reviewCount,
                      })
                }
              />
            )}
            {menu.data.status.state !== 'open' && <Typography color="text.secondary">{t('cart.closed')}</Typography>}
          </Stack>
          <Alert severity="info">{t('catalog.public.purchaseSoon')}</Alert>
          {menu.data.sections.length === 0 && <Typography color="text.secondary">{t('catalog.public.empty')}</Typography>}
          {menu.data.sections.map((section) => (
            <Card key={section.id} variant="outlined" component="section" aria-label={section.name}>
              <CardContent>
                <Typography variant="h6" component="h2" sx={{ mb: 1 }}>
                  {section.name}
                </Typography>
                <Stack divider={<Divider flexItem />} spacing={1.5}>
                  {section.items.map((item) => (
                    <MenuItemRow key={item.id} item={item} />
                  ))}
                </Stack>
              </CardContent>
            </Card>
          ))}
          {reviews.data && reviews.data.items.length > 0 && (
            <Card variant="outlined" component="section" aria-label={t('reviews.title')} data-testid="store-reviews">
              <CardContent>
                <Typography variant="h6" component="h2" sx={{ mb: 1 }}>
                  {t('reviews.title')} ({reviews.data.summary.reviewCount})
                </Typography>
                <Stack divider={<Divider flexItem />} spacing={1.5}>
                  {reviews.data.items.map((rev) => (
                    <Stack key={rev.id} spacing={0.5}>
                      <Typography fontWeight={600}>
                        {rev.authorFirstName ?? t('reviews.anonymous')} · {'★'.repeat(rev.rating)}
                      </Typography>
                      {rev.tags.length > 0 && (
                        <Typography variant="caption" color="text.secondary">
                          {rev.tags.map((tag) => t(`reviews.tags.${tag}` as MessageKey)).join(' · ')}
                        </Typography>
                      )}
                      {rev.comment && <Typography variant="body2">{rev.comment}</Typography>}
                      {rev.answerText && (
                        <Typography variant="body2" color="text.secondary">
                          <b>{t('reviews.storeReply')}:</b> {rev.answerText}
                        </Typography>
                      )}
                    </Stack>
                  ))}
                </Stack>
              </CardContent>
            </Card>
          )}
        </Stack>
      )}
    </Container>
  );
}

function MenuItemRow({ item }: { item: PublicItemDto }) {
  return (
    <Stack spacing={0.5} sx={{ opacity: item.available ? 1 : 0.55 }} data-testid="public-menu-item">
      {item.photos[0] && (
        <Box
          component="img"
          src={apiUrl(item.photos[0].thumbUrl)}
          alt={item.name}
          loading="lazy"
          sx={{ width: '100%', maxWidth: 320, aspectRatio: '4 / 3', objectFit: 'cover', borderRadius: 2 }}
        />
      )}
      <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
        <Typography fontWeight={600} sx={{ flex: 1 }}>
          {item.name}
        </Typography>
        {item.soldOut ? (
          <Chip size="small" color="warning" label={t('catalog.public.soldOut')} />
        ) : !item.available ? (
          <Chip size="small" label={t('catalog.public.unavailable')} />
        ) : null}
        {item.sizes.length > 0 ? (
          <Typography fontWeight={700}>{t('catalog.fromPrice', { price: brl.format(item.priceCents / 100) })}</Typography>
        ) : (
          <PriceTag cents={item.priceCents} />
        )}
      </Stack>
      {item.description && <Typography color="text.secondary">{item.description}</Typography>}
      {item.sizes.length > 0 && (
        <Typography variant="body2" color="text.secondary">
          {item.sizes.map((s) => `${s.name} ${brl.format(s.priceCents / 100)}`).join(' · ')}
        </Typography>
      )}
      {item.optionGroups.map((g) => (
        <Typography key={g.id} variant="body2" color="text.secondary">
          {`${g.name} (${t('catalog.groupRange', { min: g.min, max: g.max })}): ${g.options
            .map((o) => (o.priceCents ? `${o.name} +${brl.format(o.priceCents / 100)}` : o.name))
            .join(', ')}`}
        </Typography>
      ))}
      {item.allowsHalfAndHalf && <Typography variant="body2">{t('catalog.public.halfAndHalf')}</Typography>}
      {item.availableFrom && item.availableTo && (
        <Typography variant="body2" color="text.secondary">
          {t('catalog.public.hours', { from: item.availableFrom, to: item.availableTo })}
        </Typography>
      )}
    </Stack>
  );
}
