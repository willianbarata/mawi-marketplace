'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  approveReview,
  getListReviewsModerationQueryKey,
  removeReviewText,
  useListReviewsModeration,
  type ModerationReviewDto,
} from '@mawi-market/api-client/generated';
import { t } from '@mawi-market/i18n';

/** Fila de moderação de avaliações retidas pelo filtro automático (SPEC-REV-001 §6.6, CA-REV-06). */
export function ReviewModeration() {
  const queryClient = useQueryClient();
  const queue = useListReviewsModeration();
  const [error, setError] = useState<string>();

  if (queue.isLoading) return <Typography color="text.secondary">{t('common.loading')}</Typography>;
  if (queue.error instanceof ApiError && queue.error.status === 403) {
    return <Alert severity="warning">{t('reviews.moderation.noAccess')}</Alert>;
  }
  if (queue.isError) return <Alert severity="error">{t('common.error')}</Alert>;

  const items = (queue.data?.data as ModerationReviewDto[] | undefined) ?? [];

  async function act(action: () => Promise<unknown>) {
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: getListReviewsModerationQueryKey() });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    }
  }

  return (
    <Stack spacing={2}>
      <Typography variant="h6" fontWeight={700}>
        {t('reviews.moderation.title')}
      </Typography>
      <Typography variant="body2" color="text.secondary">
        {t('reviews.moderation.help')}
      </Typography>
      {error && <Alert severity="error">{error}</Alert>}
      {items.length === 0 && <Typography color="text.secondary">{t('reviews.moderation.empty')}</Typography>}
      {items.map((item) => (
        <Card key={item.id} variant="outlined" data-testid="moderation-review">
          <CardContent>
            <Stack spacing={1}>
              <Stack direction="row" spacing={1} alignItems="center" justifyContent="space-between">
                <Typography fontWeight={700}>
                  {'★'.repeat(item.rating)} · {item.target === 'courier' ? t('reviews.filterCourier') : t('reviews.filterStore')}
                </Typography>
                {item.moderationReason && <Chip size="small" color="warning" label={t('reviews.moderation.reason', { reason: item.moderationReason })} />}
              </Stack>
              {item.comment && <Typography variant="body2">{item.comment}</Typography>}
              {item.answerText && (
                <Typography variant="body2" color="text.secondary">
                  <b>{t('reviews.storeReply')}:</b> {item.answerText}
                </Typography>
              )}
              <Stack direction="row" spacing={1}>
                <Button size="small" variant="contained" onClick={() => void act(() => approveReview(item.id))}>
                  {t('reviews.moderation.approve')}
                </Button>
                <Button size="small" color="error" variant="outlined" onClick={() => void act(() => removeReviewText(item.id, { reason: item.moderationReason ?? null }))}>
                  {t('reviews.moderation.remove')}
                </Button>
              </Stack>
            </Stack>
          </CardContent>
        </Card>
      ))}
    </Stack>
  );
}
