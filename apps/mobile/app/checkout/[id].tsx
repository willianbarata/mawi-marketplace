import { useState } from 'react';
import { router, useLocalSearchParams } from 'expo-router';
import { useQueryClient } from '@tanstack/react-query';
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
import { colors } from '@mawi-market/tokens';
import { Body, Button, Card, Screen, Title } from '@mawi-market/ui-native';

const k = (key: string) => key as MessageKey;
const msgOf = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));

/** Pagamento único multi-loja e acompanhamento dos subpedidos no App MAWI (F3-APP-01 / SPEC-MKT-001). */
export default function CheckoutDetailScreen() {
  const { id } = useLocalSearchParams<{ id: string }>();
  const queryClient = useQueryClient();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  const checkout = useGetMyCheckout(id ?? '', {
    query: { enabled: Boolean(id), refetchInterval: 3_000, retry: false },
  });
  const payment = useGetCheckoutPayment(id ?? '', {
    query: { enabled: Boolean(id), refetchInterval: 3_000, retry: false },
  });

  const data = checkout.data?.status === 200 ? (checkout.data.data as CheckoutDetailDto) : undefined;
  const paymentData = payment.data?.status === 200 ? (payment.data.data as CheckoutPaymentDto) : undefined;

  async function run(action: () => Promise<unknown>) {
    setBusy(true);
    setError(undefined);
    try {
      await action();
      if (id) {
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: getGetMyCheckoutQueryKey(id) }),
          queryClient.invalidateQueries({ queryKey: getGetCheckoutPaymentQueryKey(id) }),
        ]);
      }
    } catch (e) {
      setError(msgOf(e));
    } finally {
      setBusy(false);
    }
  }

  if (!data) {
    return (
      <Screen>
        <Body muted>{t('common.loading')}</Body>
      </Screen>
    );
  }

  return (
    <Screen>
      <Title>{t('market.checkoutTitle')}</Title>
      <Body muted>{t('market.checkoutStoresCount', { count: data.orders.length })}</Body>

      <Card accent={colors.vertical.stores}>
        <Body>{t('market.singlePaymentTitle')}</Body>
        <Body>{t('orders.total', { value: formatCents(data.totalCents) })}</Body>
        {paymentData ? (
          <>
            <Body muted>{t(k(`market.paymentStatus.${paymentData.status}`))}</Body>
            {paymentData.refundedCents > 0 ? (
              <Body>
                {paymentData.totalAmountCents - paymentData.refundedCents > 0
                  ? t('market.partialRefundNotice', {
                      refunded: formatCents(paymentData.refundedCents),
                      kept: formatCents(paymentData.totalAmountCents - paymentData.refundedCents),
                    })
                  : t('market.fullRefundNotice', { refunded: formatCents(paymentData.refundedCents) })}
              </Body>
            ) : null}
            {paymentData.status === 'pending' && __DEV__ ? (
              <Button
                label={t('checkout.pixSimulate')}
                disabled={busy}
                onPress={() => run(() => marketFetch(`/api/v1/dev/payments/${paymentData.id}/pay`, { method: 'POST' }))}
                testID="mobile-dev-pay-checkout"
              />
            ) : null}
          </>
        ) : (
          <Button
            label={data.paymentMethod === 'pix' ? t('market.startPix') : t('market.payCard')}
            disabled={busy}
            onPress={() =>
              run(() =>
                startCheckoutPayment(data.checkoutId, {
                  cardToken: data.paymentMethod === 'card' ? 'tok_ok' : null,
                }),
              )
            }
            testID="mobile-start-checkout-payment"
          />
        )}
      </Card>

      <Body>{t('market.storeOrdersTitle')}</Body>
      {data.orders.map((ord) => (
        <Card key={ord.id}>
          <Body>{`${ord.sellerName} · ${t('orders.number', { number: ord.number })}`}</Body>
          <Body muted>{`${t(k(`orders.status.${ord.status}`))} · ${formatCents(ord.totalCents)}`}</Body>
          <Button
            label={t('market.viewOrder')}
            variant="outline"
            onPress={() => router.push({ pathname: '/order/[id]', params: { id: ord.id } })}
          />
        </Card>
      ))}

      {error ? <Body>{error}</Body> : null}
    </Screen>
  );
}
