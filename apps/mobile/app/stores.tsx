import { useState } from 'react';
import { Image, View } from 'react-native';
import { router } from 'expo-router';
import { apiUrl } from '@mawi-market/api-client';
import {
  useGetMarketCart,
  useSearchProducts,
  useSearchStores,
  type MarketCartDto,
  type ProductSearchResponseDto,
  type StoreSearchResponseDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { Body, Button, Card, Field, Screen, Title } from '@mawi-market/ui-native';
import { useAuth } from '../src/auth';

/** Aba Lojas no App MAWI (F3-APP-01 / SPEC-SRC-001): busca de produtos e lojas com facetas. */
export default function StoresScreen() {
  const { status } = useAuth();
  const [input, setInput] = useState('');
  const [query, setQuery] = useState('');
  const [tab, setTab] = useState<'products' | 'stores'>('products');
  const [category, setCategory] = useState<string>();
  const [inStockOnly, setInStockOnly] = useState(false);
  const [deliversToday, setDeliversToday] = useState(false);

  const cartQuery = useGetMarketCart({ query: { enabled: status === 'signedIn', retry: false } });
  const cartData = cartQuery.data?.status === 200 ? (cartQuery.data.data as MarketCartDto) : undefined;

  const productsQuery = useSearchProducts({
    q: query || undefined,
    category,
    inStockOnly,
    deliversToday: deliversToday ? true : undefined,
    sort: 'relevance',
    page: 1,
    pageSize: 20,
  });

  const storesQuery = useSearchStores({
    q: query || undefined,
    deliversToday: deliversToday ? true : undefined,
    sort: 'relevance',
    page: 1,
    pageSize: 20,
  });

  const prodData = productsQuery.data?.status === 200 ? (productsQuery.data.data as ProductSearchResponseDto) : undefined;
  const storeData = storesQuery.data?.status === 200 ? (storesQuery.data.data as StoreSearchResponseDto) : undefined;

  return (
    <Screen>
      <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
        <Title>{t('verticals.stores')}</Title>
        {status === 'signedIn' ? (
          <Button
            label={t('market.navCart', { count: cartData?.itemCount ?? 0 })}
            onPress={() => router.push('/market-cart')}
            testID="open-market-cart"
          />
        ) : null}
      </View>

      <Card accent={colors.vertical.stores}>
        <Field
          label={t('search.title')}
          value={input}
          onChangeText={setInput}
          placeholder={t('search.placeholder')}
          testID="mobile-search-input"
        />
        <Button label={t('search.submit')} onPress={() => setQuery(input.trim())} testID="mobile-search-submit" />
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8 }}>
          <Button
            label={t('search.tabProducts', { count: prodData?.total ?? 0 })}
            variant={tab === 'products' ? 'primary' : 'outline'}
            onPress={() => setTab('products')}
            testID="mobile-tab-products"
          />
          <Button
            label={t('search.tabStores', { count: storeData?.total ?? 0 })}
            variant={tab === 'stores' ? 'primary' : 'outline'}
            onPress={() => setTab('stores')}
            testID="mobile-tab-stores"
          />
        </View>
      </Card>

      {tab === 'products' ? (
        <>
          <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8 }}>
            <Button
              label={t('search.inStockOnly')}
              variant={inStockOnly ? 'primary' : 'outline'}
              onPress={() => setInStockOnly((v) => !v)}
            />
            <Button
              label={t('search.deliversToday')}
              variant={deliversToday ? 'primary' : 'outline'}
              onPress={() => setDeliversToday((v) => !v)}
            />
            {(prodData?.facets.categories ?? []).slice(0, 6).map((cat) => (
              <Button
                key={cat.value}
                label={`${cat.value} (${cat.count})`}
                variant={category === cat.value ? 'primary' : 'outline'}
                onPress={() => setCategory((cur) => (cur === cat.value ? undefined : cat.value))}
              />
            ))}
          </View>

          {productsQuery.isLoading ? <Body muted>{t('common.loading')}</Body> : null}
          {productsQuery.isError ? <Body>{t('common.error')}</Body> : null}
          {!productsQuery.isLoading && (prodData?.hits.length ?? 0) === 0 ? <Body muted>{t('search.empty')}</Body> : null}

          {(prodData?.hits ?? []).map((hit) => (
            <Card key={hit.id} testID="mobile-product-hit">
              <View style={{ flexDirection: 'row', gap: 12, alignItems: 'center' }}>
                {hit.thumbUrl ? (
                  <Image
                    source={{ uri: apiUrl(hit.thumbUrl) }}
                    style={{ width: 64, height: 64, borderRadius: 8 }}
                  />
                ) : null}
                <View style={{ flex: 1 }}>
                  <Body>{hit.name}</Body>
                  <Body muted>{`${hit.sellerName} · ${hit.categoryName}`}</Body>
                  <Body>{`${formatCents(hit.priceCents)} · ${hit.inStock ? t('search.inStock') : t('search.soldOut')}`}</Body>
                </View>
              </View>
              <Button
                label={t('market.viewProduct')}
                onPress={() =>
                  router.push({
                    pathname: '/product/[sellerSlug]/[productSlug]',
                    params: { sellerSlug: hit.sellerSlug, productSlug: hit.id },
                  })
                }
              />
            </Card>
          ))}
        </>
      ) : (
        <>
          {storesQuery.isLoading ? <Body muted>{t('common.loading')}</Body> : null}
          {!storesQuery.isLoading && (storeData?.hits.length ?? 0) === 0 ? <Body muted>{t('search.empty')}</Body> : null}
          {(storeData?.hits ?? []).map((store) => (
            <Card key={store.id} testID="mobile-store-hit">
              <Body>{store.tradeName}</Body>
              <Body muted>{`${store.district ? `${store.district} · ` : ''}${store.city}/${store.state}`}</Body>
              <Button
                label={t('search.visitStore')}
                onPress={() => router.push({ pathname: '/store/[slug]', params: { slug: store.slug } })}
              />
            </Card>
          ))}
        </>
      )}
    </Screen>
  );
}
