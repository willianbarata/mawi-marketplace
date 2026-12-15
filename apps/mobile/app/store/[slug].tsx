import { useState } from 'react';
import { Image, ScrollView, View } from 'react-native';
import { router, useLocalSearchParams } from 'expo-router';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getGetCartQueryKey,
  putCartLine,
  useGetCart,
  useGetPublicMenu,
  useListPublicStoreReviews,
  type CartDto,
  type PublicItemDto,
  type PublicMenuDto,
  type PublicSectionDto,
  type PublicStoreReviewsDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { colors } from '@mawi-market/tokens';
import { t, type MessageKey } from '@mawi-market/i18n';
import { Body, Button, Card, Field, Screen, Title } from '@mawi-market/ui-native';
import { apiUrl, useAuth } from '../../src/auth';

const k = (key: string) => key as MessageKey;

/** Página da loja: cardápio e montagem do item para a sacola (SPEC-CAT-001 §6.6, SPEC-ORD-001 §6.1). */
export default function Store() {
  const { slug } = useLocalSearchParams<{ slug: string }>();
  const { status } = useAuth();
  const menu = useGetPublicMenu(slug ?? '', { query: { enabled: !!slug, retry: false, refetchInterval: 15_000 } });
  const reviews = useListPublicStoreReviews(slug ?? '', { page: 1, pageSize: 10 }, { query: { enabled: !!slug, retry: false } });
  const cart = useGetCart({ query: { enabled: status === 'signedIn' } });
  const data = menu.data?.data as PublicMenuDto | undefined;
  const reviewsData = reviews.data?.status === 200 ? (reviews.data.data as PublicStoreReviewsDto) : undefined;
  const cartData = cart.data?.data as CartDto | undefined;
  const [open, setOpen] = useState<string>();

  if (menu.isError) {
    return (
      <Screen>
        <Body>{t('catalog.public.notFound')}</Body>
      </Screen>
    );
  }
  if (!data) return null;
  const storeOpen = data.status.state === 'open';
  const coverSrc = data.coverThumbUrl ?? data.coverUrl;
  const logoSrc = data.logoThumbUrl ?? data.logoUrl;

  return (
    <Screen>
      {coverSrc ? (
        <Image
          source={{ uri: `${apiUrl}${coverSrc}` }}
          accessibilityLabel={t('store.branding.coverAlt', { name: data.tradeName })}
          testID="store-cover"
          style={{ width: '100%', height: 132, borderRadius: 10, backgroundColor: colors.surface.muted }}
          resizeMode="cover"
        />
      ) : null}
      <View style={{ flexDirection: 'row', alignItems: 'center', gap: 12 }}>
        {logoSrc ? (
          <Image
            source={{ uri: `${apiUrl}${logoSrc}` }}
            accessibilityLabel={t('store.branding.logoAlt', { name: data.tradeName })}
            testID="store-logo"
            style={{ width: 52, height: 52, borderRadius: 10, backgroundColor: colors.surface.muted }}
            resizeMode="cover"
          />
        ) : null}
        <Title>{data.tradeName}</Title>
      </View>
      <Body muted testID="store-rating">
        {[
          t(k(`storeStatus.${data.status.state}`)),
          reviewsData
            ? reviewsData.summary.isNew || reviewsData.summary.average == null
              ? t('reviews.newStore')
              : t('reviews.ratingSummary', {
                  average: reviewsData.summary.average.toFixed(1).replace('.', ','),
                  count: reviewsData.summary.reviewCount,
                })
            : null,
        ]
          .filter(Boolean)
          .join(' · ')}
      </Body>
      {!storeOpen ? <Body muted>{t('cart.closed')}</Body> : null}
      {cartData && cartData.itemCount > 0 ? (
        <Button label={t('cart.view', { count: cartData.itemCount })} onPress={() => router.push('/cart')} testID="view-cart" />
      ) : null}
      {data.sections.length === 0 ? <Body muted>{t('catalog.public.empty')}</Body> : null}
      <ScrollView contentContainerStyle={{ gap: 12 }}>
        {data.sections.map((section) => (
          <Card key={section.id} accent={colors.vertical.delivery}>
            <Body>{section.name}</Body>
            {section.items.map((item) => (
              <View key={item.id} style={{ paddingVertical: 6, opacity: item.available ? 1 : 0.55 }} testID={`menu-item-${item.id}`}>
                {item.photos[0] ? (
                  <Image
                    source={{ uri: `${apiUrl}${item.photos[0].thumbUrl}` }}
                    accessibilityLabel={item.name}
                    style={{ width: '100%', height: 140, borderRadius: 8, marginBottom: 6 }}
                    resizeMode="cover"
                  />
                ) : null}
                <Body>{item.name}</Body>
                {item.description ? <Body muted>{item.description}</Body> : null}
                <Body muted>
                  {[
                    item.sizes.length > 0 ? item.sizes.map((s) => `${s.name} ${formatCents(s.priceCents)}`).join(' · ') : formatCents(item.priceCents),
                    item.soldOut ? t('catalog.public.soldOut') : !item.available ? t('catalog.public.unavailable') : null,
                    item.availableFrom && item.availableTo ? t('catalog.public.hours', { from: item.availableFrom, to: item.availableTo }) : null,
                  ]
                    .filter(Boolean)
                    .join(' · ')}
                </Body>
                {item.available && storeOpen && status === 'signedIn' && open !== item.id ? (
                  <Button label={t('cart.add', { value: '' }).trim()} onPress={() => setOpen(item.id)} testID={`add-${item.id}`} />
                ) : null}
                {open === item.id ? <AddToCart item={item} section={section} onDone={() => setOpen(undefined)} /> : null}
              </View>
            ))}
          </Card>
        ))}
        {reviewsData && reviewsData.items.length > 0 ? (
          <Card testID="store-reviews">
            <Body>{`${t('reviews.title')} (${reviewsData.summary.reviewCount})`}</Body>
            {reviewsData.items.map((rev) => (
              <View key={rev.id} style={{ paddingVertical: 6, gap: 2 }}>
                <Body>{`${rev.authorFirstName ?? t('reviews.anonymous')} · ${'★'.repeat(rev.rating)}`}</Body>
                {rev.tags.length > 0 ? <Body muted>{rev.tags.map((tag) => t(k(`reviews.tags.${tag}`))).join(' · ')}</Body> : null}
                {rev.comment ? <Body muted>{rev.comment}</Body> : null}
                {rev.answerText ? <Body muted>{`${t('reviews.storeReply')}: ${rev.answerText}`}</Body> : null}
              </View>
            ))}
          </Card>
        ) : null}
      </ScrollView>
      {status !== 'signedIn' ? <Button label={t('auth.signIn')} onPress={() => router.push('/login')} /> : null}
    </Screen>
  );
}

/** Tamanho, complementos, segundo sabor e quantidade; o preço final é do servidor (RN-ORD-02). */
function AddToCart({ item, section, onDone }: { item: PublicItemDto; section: PublicSectionDto; onDone: () => void }) {
  const queryClient = useQueryClient();
  const [sizeId, setSizeId] = useState<string | null>(item.sizes[0]?.id ?? null);
  const [options, setOptions] = useState<string[]>([]);
  const [second, setSecond] = useState<string | null>(null);
  const [quantity, setQuantity] = useState(1);
  const [notes, setNotes] = useState('');
  const [error, setError] = useState<string>();
  const [conflict, setConflict] = useState(false);
  const flavors = item.allowsHalfAndHalf ? section.items.filter((i) => i.id !== item.id && i.allowsHalfAndHalf && i.available) : [];

  const base = item.sizes.find((s) => s.id === sizeId)?.priceCents ?? item.priceCents;
  const secondItem = flavors.find((f) => f.id === second);
  const secondPrice = secondItem ? (secondItem.sizes.find((s) => s.name === item.sizes.find((x) => x.id === sizeId)?.name)?.priceCents ?? secondItem.priceCents) : 0;
  const extras = item.optionGroups.flatMap((g) => g.options).filter((o) => o.id && options.includes(o.id)).reduce((sum, o) => sum + o.priceCents, 0);
  const estimate = (Math.max(base, secondPrice) + extras) * quantity;

  async function add(replaceCart: boolean) {
    setError(undefined);
    try {
      await putCartLine({ lineId: null, itemId: item.id, sizeId, optionIds: options, secondFlavorId: second, quantity, notes: notes || null, replaceCart });
      await queryClient.invalidateQueries({ queryKey: getGetCartQueryKey() });
      onDone();
    } catch (e) {
      if (e instanceof ApiError && e.code === 'ordering.cart_other_store') setConflict(true);
      else setError(e instanceof ApiError ? e.message : t('common.error'));
    }
  }

  const toggle = (groupMax: number, groupIds: string[], id: string) =>
    setOptions((current) => {
      if (current.includes(id)) return current.filter((x) => x !== id);
      if (groupMax === 1) return [...current.filter((x) => !groupIds.includes(x)), id];
      return current.filter((x) => groupIds.includes(x)).length >= groupMax ? current : [...current, id];
    });

  return (
    <View style={{ gap: 8, paddingTop: 8 }} testID="add-to-cart">
      {item.sizes.length > 0 ? (
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
          {item.sizes.map((s) => (
            <Button key={s.id ?? s.name} label={`${s.id === sizeId ? '✓ ' : ''}${s.name}`} onPress={() => setSizeId(s.id)} />
          ))}
        </View>
      ) : null}
      {item.optionGroups.map((g) => (
        <View key={g.id} style={{ gap: 4 }}>
          <Body muted>{`${g.name} · ${g.min > 0 ? t('cart.chooseRange', { min: g.min, max: g.max }) : t('cart.choose', { max: g.max })}`}</Body>
          <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
            {g.options
              .filter((o) => o.active && o.id)
              .map((o) => (
                <Button
                  key={o.id}
                  label={`${options.includes(o.id!) ? '✓ ' : ''}${o.name}${o.priceCents ? ` +${formatCents(o.priceCents)}` : ''}`}
                  onPress={() => toggle(g.max, g.options.map((x) => x.id ?? ''), o.id!)}
                />
              ))}
          </View>
        </View>
      ))}
      {flavors.length > 0 ? (
        <View style={{ gap: 4 }}>
          <Body muted>{t('cart.secondFlavor')}</Body>
          <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
            <Button label={`${second === null ? '✓ ' : ''}${t('cart.none')}`} onPress={() => setSecond(null)} />
            {flavors.map((f) => (
              <Button key={f.id} label={`${second === f.id ? '✓ ' : ''}${f.name}`} onPress={() => setSecond(f.id)} />
            ))}
          </View>
        </View>
      ) : null}
      <Field label={t('cart.notes')} value={notes} onChangeText={setNotes} />
      <View style={{ flexDirection: 'row', alignItems: 'center', gap: 8 }}>
        <Button label="−" onPress={() => setQuantity((q) => Math.max(1, q - 1))} />
        <Body>{String(quantity)}</Body>
        <Button label="+" onPress={() => setQuantity((q) => Math.min(99, q + 1))} />
      </View>
      {conflict ? (
        <Card accent={colors.warning}>
          <Body>{t('cart.otherStore')}</Body>
          <Button label={t('cart.replace')} onPress={() => add(true)} testID="replace-cart" />
        </Card>
      ) : (
        <Button label={t('cart.add', { value: formatCents(estimate) })} onPress={() => add(false)} testID="confirm-add" />
      )}
      {error ? <Body>{error}</Body> : null}
    </View>
  );
}
