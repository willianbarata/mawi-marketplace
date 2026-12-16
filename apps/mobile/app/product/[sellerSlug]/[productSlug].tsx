import { useState } from 'react';
import { Image, View } from 'react-native';
import { router, useLocalSearchParams } from 'expo-router';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, apiUrl } from '@mawi-market/api-client';
import {
  getGetMarketCartQueryKey,
  putMarketCartLine,
  subscribeStockAlert,
  useListPublicProducts,
  type PublicProductsDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { Body, Button, Card, Screen, Title } from '@mawi-market/ui-native';
import { useAuth } from '../../../src/auth';

const message = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));

/** Detalhe de produto de varejo no App MAWI (F3-APP-01 / SPEC-CAT-002 / SPEC-MKT-001). */
export default function ProductDetailScreen() {
  const { sellerSlug, productSlug } = useLocalSearchParams<{ sellerSlug: string; productSlug: string }>();
  const { status } = useAuth();
  const queryClient = useQueryClient();

  const catalogQuery = useListPublicProducts(sellerSlug ?? '', { query: { enabled: Boolean(sellerSlug) } });
  const catalog = catalogQuery.data?.status === 200 ? (catalogQuery.data.data as PublicProductsDto) : undefined;
  const product = catalog?.products.find((p) => p.slug === productSlug || p.id === productSlug);

  const defaultVariant = product?.variants.find((v) => !v.soldOut) ?? product?.variants[0];
  const [selectedVariantId, setSelectedVariantId] = useState<string>();
  const [quantity, setQuantity] = useState(1);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string>();

  if (catalogQuery.isLoading) {
    return (
      <Screen>
        <Body muted>{t('common.loading')}</Body>
      </Screen>
    );
  }

  if (!catalog || !product) {
    return (
      <Screen>
        <Title>{t('market.productNotFound')}</Title>
        <Button label={t('web.backToStore')} onPress={() => router.back()} />
      </Screen>
    );
  }

  const variant = product.variants.find((v) => v.id === selectedVariantId) ?? defaultVariant;
  const storeOpen = catalog.status.state === 'open';

  async function addToCart() {
    if (!variant) return;
    if (status !== 'signedIn') {
      router.push('/login');
      return;
    }

    setBusy(true);
    setNotice(undefined);
    try {
      await putMarketCartLine({ lineId: null, productId: product!.id, variantId: variant.id, quantity });
      await queryClient.invalidateQueries({ queryKey: getGetMarketCartQueryKey() });
      setNotice(t('market.addedToMarketCart'));
    } catch (e) {
      setNotice(message(e));
    } finally {
      setBusy(false);
    }
  }

  async function notifyStock() {
    if (!variant) return;
    if (status !== 'signedIn') {
      router.push('/login');
      return;
    }

    setBusy(true);
    setNotice(undefined);
    try {
      await subscribeStockAlert({ productId: product!.id, variantId: variant.id });
      setNotice(t('market.notifyMeDone'));
    } catch (e) {
      setNotice(message(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Screen>
      <Title>{product.name}</Title>
      <Body muted>{`${catalog.tradeName}${product.brand ? ` · ${t('market.brandLabel', { brand: product.brand })}` : ''}`}</Body>

      {product.photos[0] ? (
        <Image
          source={{ uri: apiUrl(product.photos[0].url) }}
          style={{ width: '100%', height: 220, borderRadius: 12 }}
        />
      ) : null}

      <Card accent={colors.vertical.stores}>
        {variant ? (
          <>
            <Title>{formatCents(variant.priceCents)}</Title>
            {variant.compareAtPriceCents != null && variant.compareAtPriceCents > variant.priceCents ? (
              <Body muted>{formatCents(variant.compareAtPriceCents)}</Body>
            ) : null}
            <Body muted>
              {variant.soldOut ? t('search.soldOut') : t('market.stockAvailable', { count: variant.availableStock })}
            </Body>
          </>
        ) : null}

        {product.description ? <Body>{product.description}</Body> : null}

        {product.variants.length > 1 ? (
          <View style={{ gap: 8 }}>
            <Body>{t('market.chooseVariant')}</Body>
            <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8 }}>
              {product.variants.map((v) => (
                <Button
                  key={v.id}
                  label={`${v.name} · ${formatCents(v.priceCents)}`}
                  variant={variant?.id === v.id ? 'primary' : 'outline'}
                  onPress={() => {
                    setSelectedVariantId(v.id);
                    setQuantity(1);
                  }}
                />
              ))}
            </View>
          </View>
        ) : null}

        {variant && !variant.soldOut ? (
          <View style={{ gap: 8 }}>
            <View style={{ flexDirection: 'row', alignItems: 'center', gap: 12 }}>
              <Button label="-" variant="outline" onPress={() => setQuantity((q) => Math.max(1, q - 1))} />
              <Body>{`${t('web.quantity')}: ${quantity}`}</Body>
              <Button
                label="+"
                variant="outline"
                onPress={() => setQuantity((q) => Math.min(variant.availableStock, q + 1))}
              />
            </View>
            <Button
              label={t('market.addToMarketCart')}
              disabled={busy || !storeOpen}
              onPress={() => void addToCart()}
              testID="mobile-add-market-cart"
            />
          </View>
        ) : (
          <Button label={t('market.notifyMe')} variant="outline" disabled={busy} onPress={() => void notifyStock()} />
        )}

        {!storeOpen ? <Body muted>{t('cart.closed')}</Body> : null}
        {notice ? <Body>{notice}</Body> : null}
      </Card>

      <Button label={t('market.goToMarketCart')} variant="outline" onPress={() => router.push('/market-cart')} />
    </Screen>
  );
}
