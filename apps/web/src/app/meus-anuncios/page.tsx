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
  getListMyAppealsQueryKey,
  getListMyListingsQueryKey,
  useConfirmSimulatedAdPayment,
  useCreateAdOrder,
  useCreateModerationAppeal,
  useDeleteListing,
  useListAdPlans,
  useListMyAppeals,
  useListMyListings,
  useMarkListingSold,
  usePauseListing,
  usePublishListing,
  useRenewListing,
  useResumeListing,
  useUpdateListing,
  type AppealDto,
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
  const appealsQuery = useListMyAppeals({ query: { enabled: status === 'signedIn' } });
  const appeals = appealsQuery.data?.status === 200 ? (appealsQuery.data.data as AppealDto[]) : [];

  const publishMut = usePublishListing();
  const pauseMut = usePauseListing();
  const resumeMut = useResumeListing();
  const renewMut = useRenewListing();
  const soldMut = useMarkListingSold();
  const deleteMut = useDeleteListing();
  const updateMut = useUpdateListing();
  const appealMut = useCreateModerationAppeal();
  const plansQuery = useListAdPlans();
  const createAdOrderMut = useCreateAdOrder();
  const confirmAdOrderMut = useConfirmSimulatedAdPayment();

  const plans = plansQuery.data?.status === 200 ? plansQuery.data.data : [];
  const priceFor = (code: string, fallback: number) =>
    formatCents(plans.find((p) => p.code === code)?.priceCents ?? fallback);

  const [priceDrafts, setPriceDrafts] = useState<Record<string, string>>({});
  const [appealOpenId, setAppealOpenId] = useState<string | null>(null);
  const [appealText, setAppealText] = useState('');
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
    void queryClient.invalidateQueries({ queryKey: getListMyAppealsQueryKey() });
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
          <Stack direction="row" spacing={1}>
            <Button component={Link} href="/desapega/profissional" variant="outlined" data-testid="my-listings-pro-link">
              {t('ads.proNav')}
            </Button>
            <Button component={Link} href="/desapega/novo" variant="contained" data-testid="my-listings-new-btn">
              {t('classifieds.newBtn')}
            </Button>
          </Stack>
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

                        {item.status === 'rejected' && item.rejectionReason && (
                          <Alert severity="error" variant="outlined" data-testid="my-listing-rejection-reason">
                            {t('trust.appeal.rejectedReasonLabel', { reason: item.rejectionReason })}
                          </Alert>
                        )}
                        {item.status === 'under_review' && (
                          <Alert severity="warning" variant="outlined" data-testid="my-listing-under-review">
                            {t('trust.appeal.underReviewNotice')}
                          </Alert>
                        )}

                        {(() => {
                          const existingAppeal = appeals.find((a) => a.targetId === item.id);
                          const canAppeal =
                            (item.status === 'rejected' || item.status === 'under_review') &&
                            (!existingAppeal || existingAppeal.status !== 'open');
                          return (
                            <Stack spacing={1}>
                              {existingAppeal && (
                                <Chip
                                  size="small"
                                  color={
                                    existingAppeal.status === 'approved'
                                      ? 'success'
                                      : existingAppeal.status === 'rejected'
                                        ? 'error'
                                        : 'warning'
                                  }
                                  label={
                                    existingAppeal.status === 'approved'
                                      ? t('trust.appeal.statusApproved')
                                      : existingAppeal.status === 'rejected'
                                        ? t('trust.appeal.statusRejected')
                                        : t('trust.appeal.statusOpen')
                                  }
                                  sx={{ alignSelf: 'flex-start' }}
                                  data-testid="my-listing-appeal-badge"
                                />
                              )}
                              {canAppeal && appealOpenId !== item.id && (
                                <Box>
                                  <Button
                                    size="small"
                                    variant="outlined"
                                    color="warning"
                                    onClick={() => {
                                      setAppealOpenId(item.id);
                                      setAppealText('');
                                    }}
                                    data-testid="my-listing-appeal-open"
                                  >
                                    {t('trust.appeal.btn')}
                                  </Button>
                                </Box>
                              )}
                              {appealOpenId === item.id && (
                                <Stack spacing={1}>
                                  <TextField
                                    size="small"
                                    multiline
                                    minRows={2}
                                    label={t('trust.appeal.justification')}
                                    value={appealText}
                                    onChange={(e) => setAppealText(e.target.value)}
                                    inputProps={{ 'data-testid': 'my-listing-appeal-input' }}
                                  />
                                  <Stack direction="row" spacing={1}>
                                    <Button
                                      size="small"
                                      variant="contained"
                                      onClick={() =>
                                        void runAction(async () => {
                                          await appealMut.mutateAsync({
                                            data: { listingId: item.id, justification: appealText.trim() },
                                          });
                                          setAppealOpenId(null);
                                          setAppealText('');
                                        })
                                      }
                                      disabled={appealText.trim().length < 10}
                                      data-testid="my-listing-appeal-submit"
                                    >
                                      {t('trust.appeal.submit')}
                                    </Button>
                                    <Button size="small" onClick={() => setAppealOpenId(null)}>
                                      {t('trust.cancel')}
                                    </Button>
                                  </Stack>
                                </Stack>
                              )}
                            </Stack>
                          );
                        })()}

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

                        {item.status === 'published' && (
                          <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                            <Typography variant="caption" fontWeight={700} color="text.secondary">
                              {t('ads.boostTitle')}:
                            </Typography>
                            <Button
                              size="small"
                              variant="outlined"
                              color="warning"
                              disabled={createAdOrderMut.isPending || confirmAdOrderMut.isPending}
                              onClick={() =>
                                void runAction(async () => {
                                  const res = await createAdOrderMut.mutateAsync({
                                    data: { packageCode: 'bump', listingId: item.id },
                                  });
                                  if (res.status === 201) {
                                    await confirmAdOrderMut.mutateAsync({ orderId: res.data.id });
                                    setNotice(t('ads.boostActivated'));
                                  }
                                })
                              }
                              data-testid={`boost-bump-${item.id}`}
                            >
                              {t('ads.boostBumpBtn', { price: priceFor('bump', 990) })}
                            </Button>
                            <Button
                              size="small"
                              variant="outlined"
                              color="warning"
                              disabled={createAdOrderMut.isPending || confirmAdOrderMut.isPending}
                              onClick={() =>
                                void runAction(async () => {
                                  const res = await createAdOrderMut.mutateAsync({
                                    data: { packageCode: 'category_highlight', listingId: item.id },
                                  });
                                  if (res.status === 201) {
                                    await confirmAdOrderMut.mutateAsync({ orderId: res.data.id });
                                    setNotice(t('ads.boostActivated'));
                                  }
                                })
                              }
                              data-testid={`boost-category-${item.id}`}
                            >
                              {t('ads.boostCategoryBtn', { price: priceFor('category_highlight', 2990) })}
                            </Button>
                            <Button
                              size="small"
                              variant="contained"
                              color="warning"
                              disabled={createAdOrderMut.isPending || confirmAdOrderMut.isPending}
                              onClick={() =>
                                void runAction(async () => {
                                  const res = await createAdOrderMut.mutateAsync({
                                    data: { packageCode: 'home_showcase', listingId: item.id },
                                  });
                                  if (res.status === 201) {
                                    await confirmAdOrderMut.mutateAsync({ orderId: res.data.id });
                                    setNotice(t('ads.boostActivated'));
                                  }
                                })
                              }
                              data-testid="boost-showcase-btn"
                            >
                              {t('ads.boostShowcaseBtn', { price: priceFor('home_showcase', 4990) })}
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
