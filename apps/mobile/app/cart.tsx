import { useEffect, useState } from 'react';
import { View } from 'react-native';
import { router } from 'expo-router';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getGetCartQueryKey,
  getListMyAddressesQueryKey,
  listMyAddresses,
  placeOrder,
  quoteCheckout,
  removeCartLine,
  useGetCart,
  type CartDto,
  type CheckoutQuoteDto,
  type PlacedOrderDto,
  type SavedAddressDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { colors } from '@mawi-market/tokens';
import { t, type MessageKey } from '@mawi-market/i18n';
import { Body, Button, Card, Field, Screen, Title } from '@mawi-market/ui-native';

const k = (key: string) => key as MessageKey;
const message = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));

/** Sacola e fechamento do pedido (SPEC-ORD-001 §6.1/6.2): endereço, pagamento e total calculado pelo servidor. */
export default function Cart() {
  const queryClient = useQueryClient();
  const cart = useGetCart();
  const data = cart.data?.data as CartDto | undefined;
  const addresses = useQuery({ queryKey: getListMyAddressesQueryKey(), queryFn: async () => (await listMyAddresses()).data as SavedAddressDto[] });
  const [addressId, setAddressId] = useState<string>();
  const [quote, setQuote] = useState<CheckoutQuoteDto>();
  const [method, setMethod] = useState<string>();
  const [notes, setNotes] = useState('');
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const chosen = addressId ?? addresses.data?.[0]?.id;
  const lines = data?.lines ?? [];

  useEffect(() => {
    if (!chosen || lines.length === 0) return;
    setError(undefined);
    quoteCheckout({ addressId: chosen })
      .then((r) => {
        const q = r.data as CheckoutQuoteDto;
        setQuote(q);
        setMethod((m) => (m && q.paymentMethods.includes(m) ? m : q.paymentMethods[0]));
      })
      .catch((e: unknown) => {
        setQuote(undefined);
        setError(message(e));
      });
  }, [chosen, data]); // eslint-disable-line react-hooks/exhaustive-deps

  async function place() {
    if (!chosen || !method || !quote) return;
    setBusy(true);
    setError(undefined);
    try {
      const placed = (await placeOrder({ addressId: chosen, paymentMethod: method, notes: notes || null, expectedTotalCents: quote.totalCents })).data as PlacedOrderDto;
      await queryClient.invalidateQueries({ queryKey: getGetCartQueryKey() });
      router.replace({ pathname: '/order/[id]', params: { id: placed.id, priceChanged: placed.priceChanged ? '1' : '' } });
    } catch (e) {
      setError(message(e));
    } finally {
      setBusy(false);
    }
  }

  if (!data) return null;
  if (lines.length === 0) {
    return (
      <Screen>
        <Title>{t('cart.title')}</Title>
        <Body muted>{t('cart.empty')}</Body>
      </Screen>
    );
  }

  return (
    <Screen>
      <Title>{data.sellerName ?? t('cart.title')}</Title>
      <Card accent={colors.vertical.delivery}>
        {lines.map((line) => (
          <View key={line.id} style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', gap: 8 }} testID="cart-line">
            <View style={{ flex: 1 }}>
              <Body>{`${line.quantity}× ${line.name}${line.secondFlavorName ? ` / ${line.secondFlavorName}` : ''}${line.sizeName ? ` (${line.sizeName})` : ''}`}</Body>
              {line.options.length > 0 ? <Body muted>{line.options.join(', ')}</Body> : null}
              {line.problem ? <Body muted>{line.problem}</Body> : null}
            </View>
            <Body>{line.totalCents != null ? formatCents(line.totalCents) : '—'}</Body>
            <Button
              label="✕"
              onPress={async () => {
                await removeCartLine(line.id);
                await queryClient.invalidateQueries({ queryKey: getGetCartQueryKey() });
              }}
            />
          </View>
        ))}
      </Card>

      <Body>{t('checkout.address')}</Body>
      {(addresses.data ?? []).length === 0 ? (
        <Button label={t('checkout.noAddress')} onPress={() => router.push('/addresses')} />
      ) : (
        <View style={{ gap: 6 }}>
          {(addresses.data ?? []).map((a) => (
            <Button key={a.id} label={`${a.id === chosen ? '✓ ' : ''}${a.label ?? ''} ${a.street}, ${a.number}`.trim()} onPress={() => setAddressId(a.id)} />
          ))}
        </View>
      )}

      {quote ? (
        <>
          <Body>{t('checkout.payment')}</Body>
          <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
            {quote.paymentMethods.map((m) => (
              <Button key={m} label={`${m === method ? '✓ ' : ''}${t(k(`orders.method.${m}`))}`} onPress={() => setMethod(m)} testID={`method-${m}`} />
            ))}
          </View>
          <Field label={t('cart.notes')} value={notes} onChangeText={setNotes} />
          <Body muted>{`${t('orders.subtotal', { value: formatCents(quote.subtotalCents) })} · ${t('orders.deliveryFee', { value: formatCents(quote.deliveryFeeCents) })}`}</Body>
          <Body muted>{t('checkout.eta', { minutes: quote.etaMinutes })}</Body>
          {quote.minimumOrderCents > 0 ? <Body muted>{t('checkout.minimum', { value: formatCents(quote.minimumOrderCents) })}</Body> : null}
          {quote.requiresDeliveryCode ? <Body muted>{t('checkout.codeNotice')}</Body> : null}
          <Button label={t('checkout.place', { value: formatCents(quote.totalCents) })} onPress={place} disabled={busy || !method} testID="place-order" />
        </>
      ) : null}
      {error ? <Body>{error}</Body> : null}
    </Screen>
  );
}
