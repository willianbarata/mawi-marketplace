'use client';

import { use, useState } from 'react';
import Link from 'next/link';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Chip from '@mui/material/Chip';
import Container from '@mui/material/Container';
import Divider from '@mui/material/Divider';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { ApiError, marketFetch } from '@mawi-market/api-client';
import {
  answerSubstitution,
  cancelMyOrder,
  getGetMyOrderQueryKey,
  getGetMyOrderReturnQueryKey,
  getGetPaymentQueryKey,
  markReturnSent,
  requestReturn,
  startPayment,
  uploadReturnPhoto,
  useGetMyOrder,
  useGetMyOrderReturn,
  useGetPayment,
  type OrderDto,
  type PaymentDto,
  type ReturnDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useRealtime } from '@mawi-market/realtime';
import { useWebSession } from '../../WebSession';

const k = (key: string) => key as MessageKey;
const time = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' }) : '');

/** Acompanhamento do pedido em tempo real pela web (SPEC-WEB-001 RN-WEB-05, CA-WEB-04). */
export default function WebOrderDetailPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params);
  const { status } = useWebSession();
  const [error, setError] = useState<string>();

  const rt = useRealtime({
    group: id && status === 'signedIn' ? { kind: 'order', id } : null,
    enabled: !!id && status === 'signedIn',
    invalidate: id ? [getGetMyOrderQueryKey(id), getGetPaymentQueryKey(id), getGetMyOrderReturnQueryKey(id)] : [],
  });

  const order = useGetMyOrder(id, { query: { enabled: !!id && status === 'signedIn', refetchInterval: rt.pollInterval(5_000), retry: false } });
  const data = order.data?.status === 200 ? (order.data.data as OrderDto) : undefined;
  const online = data?.paymentMethod === 'pix' || data?.paymentMethod === 'card';
  const payment = useGetPayment(id, { query: { enabled: !!id && status === 'signedIn' && online, retry: false, refetchInterval: rt.pollInterval(5_000) } });
  const paymentData = payment.data?.status === 200 ? (payment.data.data as PaymentDto) : undefined;

  async function run(action: () => Promise<unknown>) {
    setError(undefined);
    try {
      await action();
      await order.refetch();
      await payment.refetch();
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    }
  }

  if (status === 'loading') {
    return (
      <Container maxWidth="md" sx={{ py: 4 }}>
        <Typography color="text.secondary">{t('common.loading')}</Typography>
      </Container>
    );
  }

  if (status !== 'signedIn') {
    return (
      <Container maxWidth="sm" sx={{ py: 4 }}>
        <Stack spacing={2}>
          <Alert severity="info">{t('web.loginRequired')}</Alert>
          <Button component={Link} href={`/entrar?next=${encodeURIComponent(`/pedidos/${id}`)}`} variant="contained" sx={{ alignSelf: 'flex-start' }}>
            {t('web.nav.signIn')}
          </Button>
        </Stack>
      </Container>
    );
  }

  if (!data) {
    return (
      <Container maxWidth="md" sx={{ py: 4 }}>
        <Typography color="text.secondary">{order.isLoading ? t('common.loading') : t('common.error')}</Typography>
      </Container>
    );
  }

  return (
    <Container maxWidth="md" sx={{ py: { xs: 2, md: 4 } }}>
      <Stack spacing={2}>
        <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
          <Typography variant="h4" component="h1" fontWeight={800}>
            {data.sellerName} · {t('orders.number', { number: data.number })}
          </Typography>
          <Stack direction="row" spacing={1}>
            <Chip
              size="small"
              color={rt.connected ? 'success' : 'default'}
              variant="outlined"
              label={rt.connected ? t('notifications.live') : t('notifications.polling')}
            />
            <Chip label={t(k(`orders.status.${data.status}`))} color="primary" data-testid="web-order-status" />
          </Stack>
        </Stack>

        {data.promisedAt && (
          <Typography variant="body2" color="text.secondary">
            {t('orders.promised', { time: time(data.promisedAt) })}
          </Typography>
        )}

        {data.status === 'awaiting_payment' && data.paymentMethod === 'pix' && (
          <Card variant="outlined">
            <CardContent>
              <Stack spacing={1.5}>
                <Typography variant="h6" fontWeight={700}>
                  {t('checkout.pixTitle')}
                </Typography>
                {paymentData?.pixCode ? (
                  <>
                    <Typography variant="body2" color="text.secondary">
                      {t('checkout.pixHelp', { time: time(paymentData.expiresAt) })}
                    </Typography>
                    <Typography variant="caption" sx={{ wordBreak: 'break-all' }}>
                      {paymentData.pixCode}
                    </Typography>
                    {process.env.NODE_ENV !== 'production' && (
                      <Button
                        variant="contained"
                        data-testid="web-simulate-pix"
                        onClick={() => void run(() => marketFetch(`/api/v1/dev/payments/${paymentData.id}/pay`, { method: 'POST' }))}
                        sx={{ alignSelf: 'flex-start' }}
                      >
                        {t('checkout.pixSimulate')}
                      </Button>
                    )}
                  </>
                ) : (
                  <Button
                    variant="contained"
                    data-testid="web-start-pix"
                    onClick={() => void run(() => startPayment(data.id, { cardToken: null }))}
                    sx={{ alignSelf: 'flex-start' }}
                  >
                    {t('checkout.pixTitle')}
                  </Button>
                )}
              </Stack>
            </CardContent>
          </Card>
        )}

        {data.status === 'awaiting_payment' && data.paymentMethod === 'card' && (
          <Card variant="outlined">
            <CardContent>
              <Button
                variant="contained"
                data-testid="web-pay-card"
                onClick={() => void run(() => startPayment(data.id, { cardToken: 'tok_approved' }))}
              >
                {t('checkout.card')}
              </Button>
            </CardContent>
          </Card>
        )}

        {data.deliveryCode && !['delivered', 'cancelled', 'rejected', 'expired'].includes(data.status) && (
          <Alert severity="warning" data-testid="web-delivery-code">
            <b>{t('myOrders.code', { code: data.deliveryCode })}</b> — {t('myOrders.codeHelp')}
          </Alert>
        )}

        {data.substitution && (
          <Alert
            severity="warning"
            action={
              <Stack direction="row" spacing={1}>
                <Button size="small" onClick={() => void run(() => answerSubstitution(data.id, { accept: true }))}>
                  {t('myOrders.acceptSubstitution')}
                </Button>
                <Button size="small" color="inherit" onClick={() => void run(() => answerSubstitution(data.id, { accept: false }))}>
                  {t('myOrders.declineSubstitution')}
                </Button>
              </Stack>
            }
          >
            {t('myOrders.substitution', { store: data.sellerName, from: data.substitution.originalName, to: data.substitution.replacementName })}
          </Alert>
        )}

        <Card variant="outlined">
          <CardContent>
            <Stack spacing={1}>
              {data.lines.map((line) => (
                <Stack key={line.id} direction="row" justifyContent="space-between" sx={{ opacity: line.removed ? 0.5 : 1 }}>
                  <Typography>
                    {`${line.quantity}× ${line.name}${line.secondFlavorName ? ` / ${line.secondFlavorName}` : ''}${line.removed ? ` (${t('orders.removed')})` : ''}`}
                  </Typography>
                  <Typography fontWeight={600}>{formatCents(line.totalCents)}</Typography>
                </Stack>
              ))}
              <Divider />
              <Typography variant="body2" color="text.secondary">
                {t('orders.deliveryFee', { value: formatCents(data.deliveryFeeCents) })}
              </Typography>
              <Typography fontWeight={700}>
                {t('orders.total', { value: formatCents(data.totalCents) })} · {t(k(`orders.method.${data.paymentMethod}`))}
              </Typography>
              {data.cancelReason && <Alert severity="info">{data.cancelReason}</Alert>}
            </Stack>
          </CardContent>
        </Card>

        {data.status === 'delivered' && data.isRetail && <OrderReturnCard orderId={data.id} />}

        {data.canCancel && (
          <Button
            variant="outlined"
            color="error"
            onClick={() => void run(() => cancelMyOrder(data.id, { reason: null }))}
            sx={{ alignSelf: 'flex-start' }}
          >
            {t('myOrders.cancel')}
          </Button>
        )}
        {error && <Alert severity="error">{error}</Alert>}
      </Stack>
    </Container>
  );
}

function OrderReturnCard({ orderId }: { orderId: string }) {
  const retQuery = useGetMyOrderReturn(orderId, {
    query: { retry: false, refetchInterval: 4_000 },
  });
  const ret = retQuery.data?.status === 200 ? (retQuery.data.data as ReturnDto) : undefined;
  const [reason, setReason] = useState<'regret' | 'defect' | 'wrong_item'>('regret');
  const [logisticsMode, setLogisticsMode] = useState<'drop_off_store' | 'store_pickup'>('drop_off_store');
  const [description, setDescription] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function submit() {
    setBusy(true);
    setError(undefined);
    try {
      await requestReturn(orderId, {
        reason,
        logisticsMode,
        description: description.trim() || null,
      });
      await retQuery.refetch();
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  async function markSent() {
    if (!ret) return;
    setBusy(true);
    setError(undefined);
    try {
      await markReturnSent(ret.id);
      await retQuery.refetch();
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  async function onPhoto(file: File | undefined) {
    if (!ret || !file) return;
    setBusy(true);
    setError(undefined);
    try {
      await uploadReturnPhoto(ret.id, { file });
      await retQuery.refetch();
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  if (ret) {
    const deadline = ret.storeConfirmDeadline
      ? new Date(ret.storeConfirmDeadline).toLocaleDateString('pt-BR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })
      : '';
    return (
      <Card variant="outlined" data-testid="web-return-card">
        <CardContent>
          <Stack spacing={1.25}>
            <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
              <Typography variant="h6" fontWeight={700}>
                {t('returns.title')}
              </Typography>
              <Chip
                size="small"
                label={t(k(`returns.status.${ret.status}`))}
                color={
                  ret.status === 'refunded'
                    ? 'success'
                    : ret.status === 'rejected'
                      ? 'error'
                      : ret.status === 'approved' || ret.status === 'item_returned'
                        ? 'primary'
                        : 'warning'
                }
                data-testid="web-return-status"
              />
            </Stack>

            <Typography variant="body2">
              {t(k(`returns.reasons.${ret.reason}`))} · <b>{t('returns.refundAmount', { value: formatCents(ret.refundAmountCents) })}</b>
            </Typography>
            <Typography variant="body2" color="text.secondary">
              {t(k(`returns.logisticsModes.${ret.logisticsMode}`))}
            </Typography>

            {ret.reverseInstructions && (
              <Alert severity="info">{t('returns.storeInstructions', { text: ret.reverseInstructions })}</Alert>
            )}

            {ret.storeConfirmDeadline && ['approved', 'item_returned'].includes(ret.status) && (
              <Typography variant="caption" color="text.secondary">
                {t('returns.autoRefundDeadline', { date: deadline })}
              </Typography>
            )}

            {ret.status === 'refunded' && (
              <Alert severity="success" data-testid="web-return-refunded">
                {t('returns.refundedNotice', { value: formatCents(ret.refundAmountCents) })}
              </Alert>
            )}

            {ret.status === 'rejected' && (
              <Alert severity="error">
                {t('returns.rejectedNotice', { reason: ret.sellerDecisionReason ?? '' })}
              </Alert>
            )}

            <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
              {ret.status === 'approved' && (
                <Button variant="contained" disabled={busy} data-testid="web-mark-returned" onClick={() => void markSent()}>
                  {t('returns.markReturned')}
                </Button>
              )}
              {!['refunded', 'rejected'].includes(ret.status) && ret.photos.length < 4 && (
                <Button component="label" variant="outlined" size="small" disabled={busy}>
                  {t('returns.addPhoto', { count: ret.photos.length })}
                  <input
                    hidden
                    type="file"
                    accept="image/jpeg,image/png,image/webp"
                    onChange={(e) => void onPhoto(e.target.files?.[0])}
                  />
                </Button>
              )}
            </Stack>

            {error && <Alert severity="error">{error}</Alert>}
          </Stack>
        </CardContent>
      </Card>
    );
  }

  return (
    <Card variant="outlined" data-testid="web-return-form">
      <CardContent>
        <Stack spacing={1.5}>
          <Typography variant="h6" fontWeight={700}>
            {t('returns.requestTitle')}
          </Typography>
          <Typography variant="body2" color="text.secondary">
            {t('returns.requestHelp')}
          </Typography>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
            <TextField
              select
              size="small"
              fullWidth
              label={t('returns.reason')}
              value={reason}
              onChange={(e) => setReason(e.target.value as 'regret' | 'defect' | 'wrong_item')}
              inputProps={{ 'data-testid': 'web-return-reason' }}
            >
              <MenuItem value="regret">{t('returns.reasons.regret')}</MenuItem>
              <MenuItem value="defect">{t('returns.reasons.defect')}</MenuItem>
              <MenuItem value="wrong_item">{t('returns.reasons.wrong_item')}</MenuItem>
            </TextField>
            <TextField
              select
              size="small"
              fullWidth
              label={t('returns.logistics')}
              value={logisticsMode}
              onChange={(e) => setLogisticsMode(e.target.value as 'drop_off_store' | 'store_pickup')}
            >
              <MenuItem value="drop_off_store">{t('returns.logisticsModes.drop_off_store')}</MenuItem>
              <MenuItem value="store_pickup">{t('returns.logisticsModes.store_pickup')}</MenuItem>
            </TextField>
          </Stack>
          <TextField
            size="small"
            multiline
            minRows={2}
            label={t('returns.description')}
            value={description}
            onChange={(e) => setDescription(e.target.value)}
            fullWidth
          />
          <Button
            variant="contained"
            disabled={busy || (reason !== 'regret' && description.trim().length < 10)}
            data-testid="web-submit-return"
            onClick={() => void submit()}
            sx={{ alignSelf: 'flex-start' }}
          >
            {t('returns.submit')}
          </Button>
          {error && <Alert severity="error">{error}</Alert>}
        </Stack>
      </CardContent>
    </Card>
  );
}
