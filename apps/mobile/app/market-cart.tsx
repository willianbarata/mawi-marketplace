import { useEffect, useState } from 'react';
import { View } from 'react-native';
import { router } from 'expo-router';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getGetMarketCartQueryKey,
  getListMyAddressesQueryKey,
  listMyAddresses,
  placeMarketCheckout,
  quoteMarketCheckout,
  removeMarketCartLine,
  setMarketCartFulfillment,
  useGetMarketCart,
  type MarketCartDto,
  type MarketCheckoutQuoteDto,
  type PlacedCheckoutDto,
  type SavedAddressDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { Body, Button, Card, Field, Screen, Title } from '@mawi-market/ui-native';

const k = (key: string) => key as MessageKey;
const msgOf = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));

/** Sacola multi-loja agrupada por loja no App MAWI (F3-APP-01 / SPEC-MKT-001). */
export default function MarketCartScreen() {
  const queryClient = useQueryClient();
  const cart = useGetMarketCart();
  const data = cart.data?.status === 200 ? (cart.data.data as MarketCartDto) : undefined;
  const addresses = useQuery({
    queryKey: getListMyAddressesQueryKey(),
    queryFn: async () => (await listMyAddresses()).data as SavedAddressDto[],
  });

  const [addressId, setAddressId] = useState<string>();
  const [quote, setQuote] = useState<MarketCheckoutQuoteDto>();
  const [method, setMethod] = useState<'pix' | 'card'>('pix');
  const [notes, setNotes] = useState('');
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);

  const chosenAddress = addressId ?? addresses.data?.[0]?.id;
  const stores = data?.groups ?? [];
  const needsAddress = stores.some((s) => s.fulfillmentMode === 'delivery');

  useEffect(() => {
    if (stores.length === 0) {
      setQuote(undefined);
      return;
    }
    if (needsAddress && !chosenAddress) {
      setQuote(undefined);
      return;
    }
    setError(undefined);
    quoteMarketCheckout({ addressId: needsAddress ? chosenAddress ?? null : null })
      .then((r) => {
        if (r.status === 200) {
          setQuote(r.data as MarketCheckoutQuoteDto);
        }
      })
      .catch((e: unknown) => {
        setQuote(undefined);
        setError(msgOf(e));
      });
  }, [chosenAddress, data, needsAddress, stores.length]);

  async function toggleFulfillment(sellerId: string, fulfillmentMode: 'delivery' | 'pickup') {
    setBusy(true);
    setError(undefined);
    try {
      await setMarketCartFulfillment(sellerId, { fulfillmentMode });
      await queryClient.invalidateQueries({ queryKey: getGetMarketCartQueryKey() });
    } catch (e) {
      setError(msgOf(e));
    } finally {
      setBusy(false);
    }
  }

  async function removeLine(lineId: string) {
    setBusy(true);
    setError(undefined);
    try {
      await removeMarketCartLine(lineId);
      await queryClient.invalidateQueries({ queryKey: getGetMarketCartQueryKey() });
    } catch (e) {
      setError(msgOf(e));
    } finally {
      setBusy(false);
    }
  }

  async function place() {
    if (!quote) return;
    setBusy(true);
    setError(undefined);
    try {
      const resp = await placeMarketCheckout({
        addressId: needsAddress ? chosenAddress ?? null : null,
        paymentMethod: method,
        notes: notes.trim() || null,
      });
      if (resp.status === 201) {
        const placed = resp.data as PlacedCheckoutDto;
        await queryClient.invalidateQueries({ queryKey: getGetMarketCartQueryKey() });
        router.replace({ pathname: '/checkout/[id]', params: { id: placed.checkoutId } });
      }
    } catch (e) {
      setError(msgOf(e));
    } finally {
      setBusy(false);
    }
  }

  if (cart.isLoading) {
    return (
      <Screen>
        <Body muted>{t('common.loading')}</Body>
      </Screen>
    );
  }

  if (!data || stores.length === 0) {
    return (
      <Screen>
        <Title>{t('market.cartTitle')}</Title>
        <Body muted>{t('market.cartEmpty')}</Body>
        <Button label={t('market.exploreStores')} onPress={() => router.push('/stores')} />
      </Screen>
    );
  }

  return (
    <Screen>
      <Title>{t('market.cartTitle')}</Title>
      <Body muted>{t('market.cartSummary', { stores: stores.length, items: data.itemCount })}</Body>

      {stores.map((store) => (
        <Card key={store.sellerId} accent={colors.vertical.stores} testID="mobile-market-store-group">
          <Body>{store.sellerName}</Body>
          <View style={{ flexDirection: 'row', gap: 8 }}>
            <Button
              label={t('market.fulfillment.delivery')}
              variant={store.fulfillmentMode === 'delivery' ? 'primary' : 'outline'}
              disabled={busy}
              onPress={() => void toggleFulfillment(store.sellerId, 'delivery')}
            />
            <Button
              label={t('market.fulfillment.pickup')}
              variant={store.fulfillmentMode === 'pickup' ? 'primary' : 'outline'}
              disabled={busy}
              onPress={() => void toggleFulfillment(store.sellerId, 'pickup')}
            />
          </View>
          {store.lines.map((line) => (
            <View
              key={line.id}
              style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}
            >
              <View style={{ flex: 1 }}>
                <Body>{`${line.quantity}× ${line.name} (${line.variantName})`}</Body>
                <Body muted>{formatCents(line.totalCents ?? 0)}</Body>
              </View>
              <Button label={t('store.remove')} variant="outline" disabled={busy} onPress={() => void removeLine(line.id)} />
            </View>
          ))}
          <Body muted>{t('orders.subtotal', { value: formatCents(store.subtotalCents) })}</Body>
        </Card>
      ))}

      {needsAddress ? (
        <Card>
          <Body>{t('web.addressTitle')}</Body>
          {(addresses.data ?? []).length === 0 ? (
            <Button label={t('web.addAddress')} onPress={() => router.push('/addresses')} />
          ) : (
            (addresses.data ?? []).map((addr) => (
              <Button
                key={addr.id}
                label={`${addr.label} · ${addr.street}, ${addr.number}`}
                variant={chosenAddress === addr.id ? 'primary' : 'outline'}
                onPress={() => setAddressId(addr.id)}
              />
            ))
          )}
        </Card>
      ) : (
        <Body muted>{t('market.addressOptional')}</Body>
      )}

      <Card>
        <Body>{t('market.singlePaymentTitle')}</Body>
        <Body muted>{t('market.singlePaymentHelp')}</Body>
        <View style={{ flexDirection: 'row', gap: 8 }}>
          <Button
            label={t(k('orders.method.pix'))}
            variant={method === 'pix' ? 'primary' : 'outline'}
            onPress={() => setMethod('pix')}
          />
          <Button
            label={t(k('orders.method.card'))}
            variant={method === 'card' ? 'primary' : 'outline'}
            onPress={() => setMethod('card')}
          />
        </View>
        <Field label={t('cart.notes')} value={notes} onChangeText={setNotes} />
        {quote ? (
          <>
            <Body muted>{t('orders.subtotal', { value: formatCents(quote.subtotalCents) })}</Body>
            <Body muted>{t('orders.deliveryFee', { value: formatCents(quote.deliveryFeeCents) })}</Body>
            <Button
              label={t('market.placeCheckout', { value: formatCents(quote.totalCents) })}
              disabled={busy}
              onPress={() => void place()}
              testID="mobile-place-market-checkout"
            />
          </>
        ) : null}
      </Card>

      {error ? <Body>{error}</Body> : null}
    </Screen>
  );
}
