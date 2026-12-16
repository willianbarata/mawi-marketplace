'use client';

import { useState } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Checkbox from '@mui/material/Checkbox';
import Chip from '@mui/material/Chip';
import Divider from '@mui/material/Divider';
import FormControlLabel from '@mui/material/FormControlLabel';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, openBlob } from '@mawi-market/api-client';
import {
  approveReturn,
  confirmReturnReceipt,
  getListSellerReturnsQueryKey,
  getReturnPhoto,
  rejectReturn,
  updateReturnLogistics,
  useListSellerReturns,
  type ReturnDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';

const k = (key: string) => key as MessageKey;
const msgOf = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));
const dateText = (iso: string | null | undefined) =>
  iso ? new Date(iso).toLocaleDateString('pt-BR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }) : '';

/** Aba Devoluções no Portal do Parceiro (SPEC-MKT-002). */
export function ReturnsTab({ canEdit }: { canEdit: boolean }) {
  const returns = useListSellerReturns(undefined, { query: { refetchInterval: 5_000 } });
  const list = (returns.data?.data ?? []) as ReturnDto[];

  return (
    <Stack spacing={2} data-testid="seller-returns-tab">
      <Typography variant="h6" fontWeight={700}>
        {t('returns.title')}
      </Typography>
      {list.length === 0 && <Typography color="text.secondary">{t('returns.sellerEmpty')}</Typography>}
      {list.map((item) => (
        <SellerReturnCard key={item.id} ret={item} canEdit={canEdit} />
      ))}
    </Stack>
  );
}

function SellerReturnCard({ ret, canEdit }: { ret: ReturnDto; canEdit: boolean }) {
  const queryClient = useQueryClient();
  const [logisticsMode, setLogisticsMode] = useState(ret.logisticsMode);
  const [instructions, setInstructions] = useState(ret.reverseInstructions ?? '');
  const [rejectReason, setRejectReason] = useState('');
  const [restock, setRestock] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function run(action: () => Promise<unknown>) {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      await queryClient.invalidateQueries({ queryKey: getListSellerReturnsQueryKey() });
    } catch (e) {
      setError(msgOf(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card variant="outlined" data-testid="seller-return-card">
      <CardContent>
        <Stack spacing={1.25}>
          <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
            <Typography variant="subtitle1" fontWeight={700}>
              {t('orders.number', { number: ret.orderNumber })} · {t(k(`returns.reasons.${ret.reason}`))}
            </Typography>
            <Stack direction="row" spacing={1}>
              {ret.restocked && <Chip size="small" color="info" variant="outlined" label={t('returns.restockedBadge')} />}
              <Chip
                size="small"
                label={t(k(`returns.status.${ret.status}`))}
                color={
                  ret.status === 'refunded'
                    ? 'success'
                    : ret.status === 'rejected'
                      ? 'error'
                      : ret.status === 'requested'
                        ? 'warning'
                        : 'primary'
                }
                data-testid="seller-return-status"
              />
            </Stack>
          </Stack>

          <Stack divider={<Divider flexItem />} spacing={0.5}>
            {ret.items.map((item) => (
              <Stack key={item.orderLineId} direction="row" justifyContent="space-between">
                <Typography variant="body2">
                  {item.quantity}× {item.name}
                </Typography>
                <Typography variant="body2" fontWeight={600}>
                  {formatCents(item.amountCents)}
                </Typography>
              </Stack>
            ))}
          </Stack>

          <Typography variant="body2" fontWeight={700}>
            {t('returns.refundAmount', { value: formatCents(ret.refundAmountCents) })} · {t(k(`returns.logisticsModes.${ret.logisticsMode}`))}
          </Typography>

          {ret.description && (
            <Typography variant="body2" color="text.secondary">
              {ret.description}
            </Typography>
          )}

          {ret.storeConfirmDeadline && ['approved', 'item_returned'].includes(ret.status) && (
            <Typography variant="caption" color="text.secondary">
              {t('returns.autoRefundDeadline', { date: dateText(ret.storeConfirmDeadline) })}
            </Typography>
          )}

          {ret.photos.length > 0 && (
            <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
              {ret.photos.map((photo, idx) => (
                <Button
                  key={photo.id}
                  size="small"
                  variant="outlined"
                  onClick={async () => {
                    const res = await getReturnPhoto(ret.id, photo.id);
                    if (res.status === 200) openBlob(res.data as unknown as Blob, `devolucao-${idx + 1}.jpg`);
                  }}
                >
                  {t('returns.viewPhoto', { index: idx + 1 })}
                </Button>
              ))}
            </Stack>
          )}

          {canEdit && ret.status === 'requested' && (
            <Stack spacing={1.25} sx={{ pt: 1 }}>
              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
                <TextField
                  select
                  size="small"
                  label={t('returns.logistics')}
                  value={logisticsMode}
                  onChange={(e) => setLogisticsMode(e.target.value)}
                  sx={{ minWidth: 220 }}
                >
                  <MenuItem value="drop_off_store">{t('returns.logisticsModes.drop_off_store')}</MenuItem>
                  <MenuItem value="store_pickup">{t('returns.logisticsModes.store_pickup')}</MenuItem>
                </TextField>
                <TextField
                  size="small"
                  fullWidth
                  label={t('returns.instructionsInput')}
                  value={instructions}
                  onChange={(e) => setInstructions(e.target.value)}
                />
                <Button
                  variant="contained"
                  disabled={busy}
                  data-testid="seller-approve-return"
                  onClick={() => void run(() => approveReturn(ret.id, { logisticsMode, instructions: instructions.trim() || null }))}
                >
                  {t('returns.approve')}
                </Button>
              </Stack>
              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
                <TextField
                  size="small"
                  fullWidth
                  label={t('returns.rejectReason')}
                  value={rejectReason}
                  onChange={(e) => setRejectReason(e.target.value)}
                />
                <Button
                  color="error"
                  variant="outlined"
                  disabled={busy || !rejectReason.trim()}
                  data-testid="seller-reject-return"
                  onClick={() => void run(() => rejectReturn(ret.id, { reason: rejectReason.trim() }))}
                >
                  {t('returns.reject')}
                </Button>
              </Stack>
            </Stack>
          )}

          {canEdit && ['approved', 'item_returned'].includes(ret.status) && (
            <Stack spacing={1.25} sx={{ pt: 1 }}>
              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1}>
                <TextField
                  select
                  size="small"
                  label={t('returns.logistics')}
                  value={logisticsMode}
                  onChange={(e) => setLogisticsMode(e.target.value)}
                  sx={{ minWidth: 220 }}
                >
                  <MenuItem value="drop_off_store">{t('returns.logisticsModes.drop_off_store')}</MenuItem>
                  <MenuItem value="store_pickup">{t('returns.logisticsModes.store_pickup')}</MenuItem>
                </TextField>
                <TextField
                  size="small"
                  fullWidth
                  label={t('returns.instructionsInput')}
                  value={instructions}
                  onChange={(e) => setInstructions(e.target.value)}
                />
                <Button
                  variant="outlined"
                  disabled={busy}
                  onClick={() => void run(() => updateReturnLogistics(ret.id, { logisticsMode, instructions: instructions.trim() || null }))}
                >
                  {t('returns.saveInstructions')}
                </Button>
              </Stack>
              <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} alignItems={{ sm: 'center' }} justifyContent="space-between">
                <FormControlLabel
                  control={<Checkbox checked={restock} onChange={(e) => setRestock(e.target.checked)} />}
                  label={t('returns.restockLabel')}
                />
                <Button
                  variant="contained"
                  color="success"
                  disabled={busy}
                  data-testid="seller-confirm-return-receipt"
                  onClick={() => void run(() => confirmReturnReceipt(ret.id, { restock }))}
                >
                  {t('returns.confirmReceipt')}
                </Button>
              </Stack>
            </Stack>
          )}

          {error && <Alert severity="error">{error}</Alert>}
        </Stack>
      </CardContent>
    </Card>
  );
}
