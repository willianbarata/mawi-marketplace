import { useState } from 'react';
import { View } from 'react-native';
import { router, useLocalSearchParams } from 'expo-router';
import { ApiError, marketFetch } from '@mawi-market/api-client';
import {
  answerSubstitution,
  cancelMyOrder,
  reorder,
  startPayment,
  useGetMyOrder,
  useGetOrderTracking,
  useGetPayment,
  type OrderDto,
  type PaymentDto,
  type TrackingDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { colors } from '@mawi-market/tokens';
import { t, type MessageKey } from '@mawi-market/i18n';
import { Body, Button, Card, Screen, Title } from '@mawi-market/ui-native';
import { TrackingMap } from '../../src/TrackingMap';

const k = (key: string) => key as MessageKey;
const time = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' }) : '');
const message = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));

/** Acompanhamento do pedido (SPEC-ORD-001 §6.5): pagamento, código, troca de item, rastreio e "pedir de novo". */
export default function OrderScreen() {
  const { id, priceChanged } = useLocalSearchParams<{ id: string; priceChanged?: string }>();
  const order = useGetMyOrder(id ?? '', { query: { enabled: !!id, refetchInterval: 5_000 } });
  const data = order.data?.data as OrderDto | undefined;
  const online = data?.paymentMethod === 'pix' || data?.paymentMethod === 'card';
  const payment = useGetPayment(id ?? '', { query: { enabled: !!id && online, retry: false, refetchInterval: 5_000 } });
  const paymentData = payment.data?.status === 200 ? (payment.data.data as PaymentDto) : undefined;
  const tracking = useGetOrderTracking(id ?? '', { query: { enabled: data?.status === 'out_for_delivery', refetchInterval: 10_000 } });
  const trackingData = tracking.data?.status === 200 ? (tracking.data.data as TrackingDto) : undefined;
  const [error, setError] = useState<string>();

  async function run(action: () => Promise<unknown>) {
    setError(undefined);
    try {
      await action();
      await order.refetch();
      await payment.refetch();
    } catch (e) {
      setError(message(e));
    }
  }

  if (!data) return null;
  return (
    <Screen>
      <Title>{`${data.sellerName} · ${t('orders.number', { number: data.number })}`}</Title>
      <Body>{t(k(`orders.status.${data.status}`))}</Body>
      {priceChanged ? <Body muted>{t('checkout.priceChanged')}</Body> : null}
      {data.promisedAt ? <Body muted>{t('orders.promised', { time: time(data.promisedAt) })}</Body> : null}

      {data.status === 'awaiting_payment' && data.paymentMethod === 'pix' ? (
        <Card accent={colors.vertical.delivery}>
          <Body>{t('checkout.pixTitle')}</Body>
          {paymentData?.pixCode ? (
            <>
              <Body muted>{t('checkout.pixHelp', { time: time(paymentData.expiresAt) })}</Body>
              <Body muted>{paymentData.pixCode}</Body>
              {__DEV__ ? (
                <Button
                  label={t('checkout.pixSimulate')}
                  onPress={() => run(() => marketFetch(`/api/v1/dev/payments/${paymentData.id}/pay`, { method: 'POST' }))}
                  testID="simulate-pix"
                />
              ) : null}
            </>
          ) : (
            <Button label={t('checkout.pixTitle')} onPress={() => run(() => startPayment(data.id, { cardToken: null }))} testID="start-pix" />
          )}
        </Card>
      ) : null}
      {data.status === 'awaiting_payment' && data.paymentMethod === 'card' ? (
        <Card accent={colors.vertical.delivery}>
          {/* Cartão tokenizado pelo PSP (RN-PAY-06). No PSP simulado, tokens de teste. */}
          <Button label={t('checkout.card')} onPress={() => run(() => startPayment(data.id, { cardToken: 'tok_approved' }))} testID="pay-card" />
          {__DEV__ ? <Button label={t('checkout.cardDeclined')} onPress={() => run(() => startPayment(data.id, { cardToken: 'tok_declined' }))} /> : null}
        </Card>
      ) : null}

      {data.deliveryCode && !['delivered', 'cancelled', 'rejected', 'expired'].includes(data.status) ? (
        <Card accent={colors.warning}>
          <Body>{t('myOrders.code', { code: data.deliveryCode })}</Body>
          <Body muted>{t('myOrders.codeHelp')}</Body>
        </Card>
      ) : null}

      {data.substitution ? (
        <Card accent={colors.warning}>
          <Body>{t('myOrders.substitution', { store: data.sellerName, from: data.substitution.originalName, to: data.substitution.replacementName })}</Body>
          <Button label={t('myOrders.acceptSubstitution')} onPress={() => run(() => answerSubstitution(data.id, { accept: true }))} />
          <Button label={t('myOrders.declineSubstitution')} onPress={() => run(() => answerSubstitution(data.id, { accept: false }))} />
        </Card>
      ) : null}

      {trackingData && trackingData.latitude != null ? (
        <Card accent={colors.vertical.delivery}>
          <Body>{`${t('myOrders.tracking')}${trackingData.courierName ? ` · ${trackingData.courierName}` : ''}`}</Body>
          <TrackingMap latitude={trackingData.latitude} longitude={trackingData.longitude ?? 0} />
          <Body muted>{t('myOrders.trackingUpdated', { time: time(trackingData.positionAt) })}</Body>
        </Card>
      ) : null}

      <Card>
        {data.lines.map((line) => (
          <View key={line.id} style={{ flexDirection: 'row', justifyContent: 'space-between', opacity: line.removed ? 0.5 : 1 }}>
            <Body>{`${line.quantity}× ${line.name}${line.secondFlavorName ? ` / ${line.secondFlavorName}` : ''}${line.removed ? ` (${t('orders.removed')})` : ''}`}</Body>
            <Body>{formatCents(line.totalCents)}</Body>
          </View>
        ))}
        <Body muted>{t('orders.deliveryFee', { value: formatCents(data.deliveryFeeCents) })}</Body>
        <Body>{`${t('orders.total', { value: formatCents(data.totalCents) })} · ${t(k(`orders.method.${data.paymentMethod}`))}`}</Body>
        {data.cancelReason ? <Body muted>{data.cancelReason}</Body> : null}
      </Card>

      {data.canCancel ? <Button label={t('myOrders.cancel')} onPress={() => run(() => cancelMyOrder(data.id, { reason: null }))} testID="cancel-order" /> : null}
      {['delivered', 'cancelled', 'rejected', 'expired'].includes(data.status) ? (
        <Button
          label={t('myOrders.reorder')}
          onPress={() =>
            run(async () => {
              await reorder(data.id);
              router.push('/cart');
            })
          }
        />
      ) : null}
      {error ? <Body>{error}</Body> : null}
    </Screen>
  );
}
