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
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { ApiError, marketFetch } from '@mawi-market/api-client';
import {
  getGetCheckoutPaymentQueryKey,
  getGetMyCheckoutQueryKey,
  startCheckoutPayment,
  useGetCheckoutPayment,
  useGetMyCheckout,
  type CheckoutDetailDto,
  type CheckoutPaymentDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useRealtime } from '@mawi-market/realtime';
import { useWebSession } from '../../WebSession';

const k = (key: string) => key as MessageKey;
const time = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' }) : '');

/** Acompanhamento do pedido-pai multi-loja, pagamento único e estorno parcial (SPEC-MKT-001). */
export default function CheckoutDetailPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params);
  const { status } = useWebSession();
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);

  const checkout = useGetMyCheckout(id, {
    query: { enabled: !!id && status === 'signedIn', refetchInterval: 3_000, retry: false },
  });
  const data = checkout.data?.status === 200 ? (checkout.data.data as CheckoutDetailDto) : undefined;
  const firstOrderId = data?.orders[0]?.id;

  const rt = useRealtime({
    group: firstOrderId && status === 'signedIn' ? { kind: 'order', id: firstOrderId } : null,
    enabled: !!firstOrderId && status === 'signedIn',
    invalidate: id ? [getGetMyCheckoutQueryKey(id), getGetCheckoutPaymentQueryKey(id)] : [],
  });

  const payment = useGetCheckoutPayment(id, {
    query: { enabled: !!id && status === 'signedIn', refetchInterval: 3_000, retry: false },
  });
  const paymentData = payment.data?.status === 200 ? (payment.data.data as CheckoutPaymentDto) : undefined;

  async function run(action: () => Promise<unknown>) {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      await Promise.all([checkout.refetch(), payment.refetch()]);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    } finally {
      setBusy(false);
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
          <Button component={Link} href={`/entrar?next=${encodeURIComponent(`/checkouts/${id}`)}`} variant="contained" sx={{ alignSelf: 'flex-start' }}>
            {t('web.nav.signIn')}
          </Button>
        </Stack>
      </Container>
    );
  }

  if (!data) {
    return (
      <Container maxWidth="md" sx={{ py: 4 }}>
        <Typography color="text.secondary">{checkout.isLoading ? t('common.loading') : t('common.error')}</Typography>
      </Container>
    );
  }

  const awaitingPayment = data.orders.some((o) => o.status === 'awaiting_payment');
  const netCharged = paymentData ? Math.max(0, paymentData.totalAmountCents - paymentData.refundedCents) : data.totalCents;

  return (
    <Container maxWidth="md" sx={{ py: { xs: 2, md: 4 } }}>
      <Stack spacing={2.5}>
        <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
          <Stack spacing={0.25}>
            <Typography variant="h4" component="h1" fontWeight={800}>
              {t('market.checkoutTitle')}
            </Typography>
            <Typography variant="body2" color="text.secondary">
              {t('market.checkoutStoresCount', { count: data.orders.length })}
            </Typography>
          </Stack>
          <Stack direction="row" spacing={1}>
            <Chip
              size="small"
              color={rt.connected ? 'success' : 'default'}
              variant="outlined"
              label={rt.connected ? t('notifications.live') : t('notifications.polling')}
            />
            {paymentData && (
              <Chip
                label={t(k(`market.paymentStatus.${paymentData.status}`))}
                color={
                  paymentData.status === 'captured'
                    ? 'success'
                    : paymentData.status === 'partially_refunded'
                      ? 'warning'
                      : paymentData.status === 'refunded' || paymentData.status === 'expired' || paymentData.status === 'failed'
                        ? 'error'
                        : 'primary'
                }
                data-testid="checkout-payment-status"
              />
            )}
          </Stack>
        </Stack>

        <Card variant="outlined">
          <CardContent>
            <Stack spacing={1.5}>
              <Typography variant="h6" fontWeight={700}>
                {t('market.singlePaymentTitle')} · {formatCents(data.totalCents)}
              </Typography>

              {awaitingPayment && data.paymentMethod === 'pix' && (
                <>
                  {paymentData?.pixCode ? (
                    <>
                      <Typography variant="body2" color="text.secondary">
                        {t('checkout.pixHelp', { time: time(paymentData.expiresAt) })}
                      </Typography>
                      <Typography variant="caption" sx={{ wordBreak: 'break-all' }} data-testid="checkout-pix-code">
                        {paymentData.pixCode}
                      </Typography>
                      {process.env.NODE_ENV !== 'production' && (
                        <Button
                          variant="contained"
                          disabled={busy}
                          data-testid="checkout-simulate-pix"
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
                      disabled={busy}
                      data-testid="checkout-start-pix"
                      onClick={() => void run(() => startCheckoutPayment(data.checkoutId, { cardToken: null }))}
                      sx={{ alignSelf: 'flex-start' }}
                    >
                      {t('market.startPix')}
                    </Button>
                  )}
                </>
              )}

              {awaitingPayment && data.paymentMethod === 'card' && (
                <Button
                  variant="contained"
                  disabled={busy}
                  data-testid="checkout-pay-card"
                  onClick={() => void run(() => startCheckoutPayment(data.checkoutId, { cardToken: 'tok_approved' }))}
                  sx={{ alignSelf: 'flex-start' }}
                >
                  {t('market.payCard')}
                </Button>
              )}

              {paymentData && paymentData.status !== 'pending' && (
                <Stack direction="row" spacing={2} flexWrap="wrap" useFlexGap>
                  <Typography variant="body2" data-testid="checkout-paid-amount">
                    {t('market.paidAmount', { value: formatCents(paymentData.totalAmountCents) })}
                  </Typography>
                  {paymentData.refundedCents > 0 && (
                    <>
                      <Typography variant="body2" color="warning.main" fontWeight={700} data-testid="checkout-refunded-amount">
                        {t('market.refundedAmount', { value: formatCents(paymentData.refundedCents) })}
                      </Typography>
                      <Typography variant="body2" fontWeight={700} data-testid="checkout-net-amount">
                        {t('market.netChargedAmount', { value: formatCents(netCharged) })}
                      </Typography>
                    </>
                  )}
                </Stack>
              )}

              {paymentData?.status === 'partially_refunded' && (
                <Alert severity="warning" data-testid="checkout-partial-refund-alert">
                  {t('market.partialRefundNotice', {
                    refunded: formatCents(paymentData.refundedCents),
                    kept: formatCents(netCharged),
                  })}
                </Alert>
              )}

              {paymentData?.status === 'refunded' && (
                <Alert severity="info" data-testid="checkout-full-refund-alert">
                  {t('market.fullRefundNotice', { refunded: formatCents(paymentData.refundedCents) })}
                </Alert>
              )}
            </Stack>
          </CardContent>
        </Card>

        <Typography variant="h6" fontWeight={700}>
          {t('market.storeOrdersTitle')}
        </Typography>

        {data.orders.map((order) => {
          const part = paymentData?.orders.find((p) => p.orderId === order.id);
          return (
            <Card key={order.id} variant="outlined" data-testid="checkout-suborder">
              <CardContent>
                <Stack spacing={1.25}>
                  <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
                    <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                      <Typography variant="h6" fontWeight={700}>
                        {order.sellerName} · {t('orders.number', { number: order.number })}
                      </Typography>
                      {order.fulfillmentMode === 'pickup' && (
                        <Chip size="small" color="info" variant="outlined" label={t('market.pickupBadge')} />
                      )}
                    </Stack>
                    <Chip
                      size="small"
                      label={t(k(`orders.status.${order.status}`))}
                      color={
                        order.status === 'rejected' || order.status === 'cancelled' || order.status === 'expired'
                          ? 'error'
                          : order.status === 'accepted' || order.status === 'delivered'
                            ? 'success'
                            : 'primary'
                      }
                      data-testid="checkout-suborder-status"
                    />
                  </Stack>

                  <Stack divider={<Divider flexItem />} spacing={0.5}>
                    {order.lines.map((line) => (
                      <Stack key={line.id} direction="row" justifyContent="space-between">
                        <Typography variant="body2">
                          {line.quantity}× {line.name}
                          {line.sizeName ? ` (${line.sizeName})` : ''}
                        </Typography>
                        <Typography variant="body2" fontWeight={600}>
                          {formatCents(line.totalCents)}
                        </Typography>
                      </Stack>
                    ))}
                  </Stack>

                  {order.deliveryCode && !['delivered', 'cancelled', 'rejected', 'expired'].includes(order.status) && (
                    <Alert severity="info">
                      {order.fulfillmentMode === 'pickup'
                        ? t('market.pickupCode', { code: order.deliveryCode })
                        : t('myOrders.code', { code: order.deliveryCode })}
                    </Alert>
                  )}

                  {part && part.refundedCents > 0 && (
                    <Typography variant="body2" color="warning.main" fontWeight={700} data-testid="checkout-suborder-refund">
                      {t('market.storeRefunded', { value: formatCents(part.refundedCents) })}
                    </Typography>
                  )}

                  <Stack direction="row" justifyContent="space-between" alignItems="center" flexWrap="wrap" spacing={1}>
                    <Typography variant="body2" color="text.secondary">
                      {t('orders.subtotal', { value: formatCents(order.subtotalCents) })} ·{' '}
                      {order.fulfillmentMode === 'pickup'
                        ? t('market.pickupFree')
                        : t('orders.deliveryFee', { value: formatCents(order.deliveryFeeCents) })}{' '}
                      · <b>{t('orders.total', { value: formatCents(order.totalCents) })}</b>
                    </Typography>
                    <Button component={Link} href={`/pedidos/${order.id}`} size="small">
                      {t('market.viewOrder')}
                    </Button>
                  </Stack>
                </Stack>
              </CardContent>
            </Card>
          );
        })}

        {error && <Alert severity="error">{error}</Alert>}
      </Stack>
    </Container>
  );
}
