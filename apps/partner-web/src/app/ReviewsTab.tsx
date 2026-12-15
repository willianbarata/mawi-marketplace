'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import Stack from '@mui/material/Stack';
import Tab from '@mui/material/Tab';
import Tabs from '@mui/material/Tabs';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  answerReview,
  getListSellerReviewsQueryKey,
  useListSellerReviews,
  type SellerReviewDto,
  type SellerReviewsPageDto,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';

const k = (key: string) => key as MessageKey;
const messageOf = (error: unknown) => (error instanceof ApiError ? error.message : t('common.error'));

/** Aba Avaliações no Portal do Parceiro (SPEC-REV-001 §6.6): resposta única da loja e média dos entregadores. */
export function ReviewsTab() {
  const [target, setTarget] = useState<'all' | 'store' | 'courier'>('all');
  const params = target === 'all' ? { page: 1, pageSize: 20 } : { target, page: 1, pageSize: 20 };
  const query = useListSellerReviews(params);
  const data = query.data?.status === 200 ? (query.data.data as SellerReviewsPageDto) : undefined;

  if (query.isLoading) return <Typography color="text.secondary">{t('common.loading')}</Typography>;
  if (query.isError) return <Alert severity="error">{messageOf(query.error)}</Alert>;
  if (!data) return null;

  return (
    <Stack spacing={2}>
      <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
        <Chip
          color="primary"
          data-testid="portal-store-rating"
          label={
            data.storeSummary.isNew || data.storeSummary.average == null
              ? `${t('reviews.newStore')} (${t('reviews.reviewCount', { count: data.storeSummary.reviewCount })})`
              : t('reviews.ratingSummary', {
                  average: data.storeSummary.average.toFixed(1).replace('.', ','),
                  count: data.storeSummary.reviewCount,
                })
          }
        />
      </Stack>

      {data.couriers.length > 0 && (
        <Card variant="outlined">
          <CardContent>
            <Typography variant="subtitle1" fontWeight={700} gutterBottom>
              {t('reviews.couriersTitle')}
            </Typography>
            <Stack spacing={0.5}>
              {data.couriers.map((c) => (
                <Typography key={c.courierAccountId} variant="body2">
                  {c.courierName ?? t('orders.courier')} ·{' '}
                  {c.average != null ? `★ ${c.average.toFixed(1).replace('.', ',')}` : t('reviews.newStore')} ({c.reviewCount})
                </Typography>
              ))}
            </Stack>
          </CardContent>
        </Card>
      )}

      <Tabs value={target} onChange={(_, v: 'all' | 'store' | 'courier') => setTarget(v)}>
        <Tab value="all" label={t('reviews.filterAll')} />
        <Tab value="store" label={t('reviews.filterStore')} />
        <Tab value="courier" label={t('reviews.filterCourier')} />
      </Tabs>

      {data.items.length === 0 && <Typography color="text.secondary">{t('reviews.empty')}</Typography>}
      {data.items.map((item) => (
        <SellerReviewCard key={item.id} review={item} />
      ))}
    </Stack>
  );
}

function SellerReviewCard({ review }: { review: SellerReviewDto }) {
  const queryClient = useQueryClient();
  const [answer, setAnswer] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function send() {
    if (!answer.trim()) return;
    setBusy(true);
    setError(undefined);
    try {
      await answerReview(review.id, { text: answer.trim() });
      setAnswer('');
      await queryClient.invalidateQueries({ queryKey: getListSellerReviewsQueryKey() });
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card variant="outlined" data-testid="seller-review">
      <CardContent>
        <Stack spacing={1}>
          <Stack direction="row" justifyContent="space-between" alignItems="center" spacing={1}>
            <Typography fontWeight={700}>
              {review.target === 'courier' ? t('reviews.courierNoName') : (review.authorFirstName ?? t('reviews.anonymous'))} · {'★'.repeat(review.rating)}
            </Typography>
            <Stack direction="row" spacing={1} alignItems="center">
              <Chip size="small" label={review.target === 'courier' ? t('reviews.filterCourier') : t('reviews.filterStore')} />
              {review.textState === 'in_moderation' && <Chip size="small" color="warning" label={t('reviews.inModeration')} />}
              <Typography variant="caption" color="text.secondary">
                {new Date(review.submittedAt).toLocaleDateString('pt-BR')}
              </Typography>
            </Stack>
          </Stack>
          {review.tags.length > 0 && (
            <Typography variant="caption" color="text.secondary">
              {review.tags.map((tag) => t(k(`reviews.tags.${tag}`))).join(' · ')}
            </Typography>
          )}
          {review.comment && <Typography variant="body2">{review.comment}</Typography>}
          {review.answerText && (
            <>
              <Divider />
              <Typography variant="body2" color="text.secondary">
                <b>{t('reviews.storeReply')}:</b> {review.answerText}
              </Typography>
            </>
          )}
          {review.canAnswer && (
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ pt: 1 }}>
              <TextField
                size="small"
                fullWidth
                label={t('reviews.answerPlaceholder')}
                value={answer}
                onChange={(e) => setAnswer(e.target.value)}
              />
              <Button variant="contained" disabled={busy || !answer.trim()} onClick={() => void send()}>
                {t('reviews.answer')}
              </Button>
            </Stack>
          )}
          {error && <Alert severity="error">{error}</Alert>}
        </Stack>
      </CardContent>
    </Card>
  );
}
