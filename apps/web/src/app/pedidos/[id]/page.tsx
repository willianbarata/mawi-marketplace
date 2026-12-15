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
  answerSubstitution,
  cancelMyOrder,
  getGetMyOrderQueryKey,
  getGetPaymentQueryKey,
  startPayment,
  useGetMyOrder,
  useGetPayment,
  type OrderDto,
  type PaymentDto,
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
    invalidate: id ? [getGetMyOrderQueryKey(id), getGetPaymentQueryKey(id)] : [],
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
