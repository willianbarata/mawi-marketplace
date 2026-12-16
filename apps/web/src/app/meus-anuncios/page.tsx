'use client';

import { useState } from 'react';
import Link from 'next/link';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getListMyListingsQueryKey,
  useDeleteListing,
  useListMyListings,
  useMarkListingSold,
  usePauseListing,
  usePublishListing,
  useRenewListing,
  useResumeListing,
  useUpdateListing,
  type MyListingDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { resolvePublicUrl } from '../../lib/seo';
import { useWebSession } from '../WebSession';

function statusColor(status: string): 'default' | 'success' | 'warning' | 'error' | 'info' {
  switch (status) {
    case 'published':
      return 'success';
    case 'paused':
    case 'under_review':
      return 'warning';
    case 'rejected':
    case 'expired':
      return 'error';
    case 'sold':
      return 'info';
    default:
      return 'default';
  }
}

function errorText(err: unknown): string {
  if (err instanceof ApiError) return err.message;
  return err instanceof Error ? err.message : String(err);
}

export default function MyListingsPage() {
  const { status, apiUrl } = useWebSession();
  const queryClient = useQueryClient();
  const query = useListMyListings({ query: { enabled: status === 'signedIn' } });
  const listings = query.data?.status === 200 ? (query.data.data as MyListingDto[]) : [];

  const publishMut = usePublishListing();
  const pauseMut = usePauseListing();
  const resumeMut = useResumeListing();
  const renewMut = useRenewListing();
  const soldMut = useMarkListingSold();
  const deleteMut = useDeleteListing();
  const updateMut = useUpdateListing();

  const [priceDrafts, setPriceDrafts] = useState<Record<string, string>>({});
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  if (status === 'loading') return null;

  if (status !== 'signedIn') {
    return (
      <Container maxWidth="sm" sx={{ py: 5 }}>
        <Card variant="outlined">
          <CardContent>
            <Stack spacing={2}>
              <Typography variant="h5" fontWeight={800}>
                {t('classifieds.mine.title')}
              </Typography>
              <Typography color="text.secondary">{t('classifieds.form.loginRequired')}</Typography>
              <Button component={Link} href="/entrar?next=/meus-anuncios" variant="contained">
                {t('web.nav.signIn')}
              </Button>
            </Stack>
          </CardContent>
        </Card>
      </Container>
    );
  }

  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: getListMyListingsQueryKey() });
  };

  const runAction = async (fn: () => Promise<unknown>) => {
    setError(null);
    setNotice(null);
    try {
      await fn();
      setNotice(t('classifieds.mine.actionDone'));
      refresh();
    } catch (err) {
      setError(errorText(err));
    }
  };

  const handlePriceUpdate = async (item: MyListingDto) => {
    const raw = (priceDrafts[item.id] ?? '').trim().replace(/\./g, '').replace(',', '.');
    const num = Number(raw);
    if (!raw || !Number.isFinite(num) || num < 0) return;
    await runAction(() =>
      updateMut.mutateAsync({
        id: item.id,
        data: {
          categoryId: item.categoryId,
          title: item.title,
          description: item.description,
          priceCents: Math.round(num * 100),
          condition: item.condition,
          acceptsTrade: item.acceptsTrade,
          attributes: item.attributes ?? {},
          city: item.city,
          state: item.state,
          district: item.district,
        },
      }),
    );
  };

  return (
    <Container maxWidth="md" sx={{ py: { xs: 3, md: 5 } }}>
      <Stack spacing={3}>
        <Stack direction={{ xs: 'column', sm: 'row' }} justifyContent="space-between" alignItems={{ sm: 'center' }} spacing={2}>
          <Box>
            <Typography variant="h4" component="h1" fontWeight={800}>
              {t('classifieds.mine.title')}
            </Typography>
            <Typography color="text.secondary">{t('classifieds.mine.subtitle')}</Typography>
          </Box>
          <Button component={Link} href="/desapega/novo" variant="contained" data-testid="my-listings-new-btn">
            {t('classifieds.newBtn')}
          </Button>
        </Stack>

        {error && <Alert severity="error">{error}</Alert>}
        {notice && <Alert severity="success">{notice}</Alert>}

        {listings.length === 0 ? (
          <Card variant="outlined">
            <CardContent>
              <Typography color="text.secondary">{t('classifieds.mine.empty')}</Typography>
            </CardContent>
          </Card>
        ) : (
          <Stack spacing={2}>
            {listings.map((item) => {
              const cover = item.photos[0] ? resolvePublicUrl(apiUrl, item.photos[0].thumbUrl) : null;
              return (
                <Card key={item.id} variant="outlined" data-testid="my-listing-card">
                  <CardContent>
                    <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
                      {cover && (
                        <Box
                          component="img"
                          src={cover}
                          alt={item.title}
                          sx={{
                            width: { xs: '100%', sm: 120 },
                            height: 100,
                            objectFit: 'cover',
                            borderRadius: 1.5,
                            bgcolor: colors.surface.muted,
                            flexShrink: 0,
                          }}
                        />
                      )}
                      <Stack spacing={1} sx={{ flex: 1 }}>
                        <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                          <Typography variant="h6" fontWeight={700}>
                            {item.title}
                          </Typography>
                          <Chip
                            size="small"
                            color={statusColor(item.status)}
                            label={t(`classifieds.status.${item.status}` as MessageKey)}
                            data-testid="my-listing-status"
                          />
                        </Stack>

                        <Stack direction="row" spacing={1.5} alignItems="baseline">
                          <Typography variant="subtitle1" fontWeight={800} color="primary" data-testid="my-listing-price">
                            {item.priceCents != null ? formatCents(item.priceCents) : t('classifieds.priceToAgree')}
                          </Typography>
                          {item.previousPriceCents != null &&
                            item.priceCents != null &&
                            item.priceCents < item.previousPriceCents && (
                              <Typography variant="caption" color="text.secondary" sx={{ textDecoration: 'line-through' }}>
                                {formatCents(item.previousPriceCents)}
                              </Typography>
                            )}
                          <Typography variant="caption" color="text.secondary">
                            {`${item.district} · ${item.city}/${item.state}`}
                          </Typography>
                        </Stack>

                        {item.status === 'published' && (
                          <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                            <TextField
                              size="small"
                              label={t('classifieds.mine.newPriceLabel')}
                              value={priceDrafts[item.id] ?? ''}
                              onChange={(e) => setPriceDrafts((prev) => ({ ...prev, [item.id]: e.target.value }))}
                              sx={{ width: 170 }}
                              inputProps={{ 'data-testid': `listing-new-price-${item.id}` }}
                            />
                            <Button
                              size="small"
                              variant="outlined"
                              onClick={() => void handlePriceUpdate(item)}
                              data-testid={`listing-update-price-${item.id}`}
                            >
                              {t('classifieds.mine.updatePriceBtn')}
                            </Button>
                          </Stack>
                        )}

                        <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                          {item.status === 'published' && (
                            <Button
                              component={Link}
                              href={`/desapega/${item.slug}`}
                              size="small"
                              data-testid="my-listing-view-public"
                            >
                              {t('classifieds.mine.viewPublic')}
                            </Button>
                          )}
                          {item.status !== 'sold' && (
                            <Button component={Link} href={`/desapega/novo?id=${item.id}`} size="small">
                              {t('classifieds.mine.edit')}
                            </Button>
                          )}
                          {item.status === 'draft' && (
                            <Button
                              size="small"
                              variant="contained"
                              onClick={() => void runAction(() => publishMut.mutateAsync({ id: item.id }))}
                            >
                              {t('classifieds.mine.publish')}
                            </Button>
                          )}
                          {item.status === 'published' && (
                            <Button
                              size="small"
                              onClick={() => void runAction(() => pauseMut.mutateAsync({ id: item.id }))}
                              data-testid="my-listing-pause"
                            >
                              {t('classifieds.mine.pause')}
                            </Button>
                          )}
                          {item.status === 'paused' && (
                            <Button
                              size="small"
                              onClick={() => void runAction(() => resumeMut.mutateAsync({ id: item.id }))}
                              data-testid="my-listing-resume"
                            >
                              {t('classifieds.mine.resume')}
                            </Button>
                          )}
                          {item.canFreeRenew && (
                            <Button
                              size="small"
                              color="success"
                              variant="outlined"
                              onClick={() => void runAction(() => renewMut.mutateAsync({ id: item.id }))}
                            >
                              {t('classifieds.mine.renewFree')}
                            </Button>
                          )}
                          {(item.status === 'published' || item.status === 'paused') && (
                            <Button
                              size="small"
                              color="info"
                              variant="outlined"
                              onClick={() => void runAction(() => soldMut.mutateAsync({ id: item.id, data: { buyerAccountId: null } }))}
                              data-testid="my-listing-mark-sold"
                            >
                              {t('classifieds.mine.markSold')}
                            </Button>
                          )}
                          <Button
                            size="small"
                            color="error"
                            onClick={() => void runAction(() => deleteMut.mutateAsync({ id: item.id }))}
                          >
                            {t('classifieds.mine.remove')}
                          </Button>
                        </Stack>
                      </Stack>
                    </Stack>
                  </CardContent>
                </Card>
              );
            })}
          </Stack>
        )}
      </Stack>
    </Container>
  );
}
