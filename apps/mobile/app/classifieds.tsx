import { useState } from 'react';
import { Image, View } from 'react-native';
import { router } from 'expo-router';
import { apiUrl } from '@mawi-market/api-client';
import {
  useGetCategoryTree,
  useListHomeShowcase,
  useSearchListings,
  type CategoryNodeDto,
  type ListingSearchResponseDto,
  type ShowcaseListingDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { Body, Button, Card, Field, Screen, Title } from '@mawi-market/ui-native';
import { useAuth } from '../src/auth';

function resolveMedia(path: string | null | undefined): string | undefined {
  if (!path) return undefined;
  return path.startsWith('http') ? path : apiUrl(path);
}

/** Aba Desapega no App MAWI (F4-APP-01): vitrine, busca tolerante a erro e atalhos para anunciar/chat. */
export default function ClassifiedsScreen() {
  const { status } = useAuth();
  const [input, setInput] = useState('');
  const [query, setQuery] = useState('');
  const [categoryId, setCategoryId] = useState<string>();

  const catsQuery = useGetCategoryTree({ vertical: 'classifieds' });
  const categories = ((catsQuery.data?.data as CategoryNodeDto[] | undefined) ?? []).filter(
    (c) => !c.name.toLowerCase().includes('proibido'),
  );

  const showcaseQuery = useListHomeShowcase({ limit: 8 });
  const showcase = showcaseQuery.data?.status === 200 ? (showcaseQuery.data.data as ShowcaseListingDto[]) : [];

  const searchQuery = useSearchListings({
    q: query || undefined,
    categoryId,
    sort: 'relevance',
    page: 1,
    pageSize: 25,
  });
  const searchData = searchQuery.data?.status === 200 ? (searchQuery.data.data as ListingSearchResponseDto) : undefined;

  return (
    <Screen>
      <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 8 }}>
        <Title>{t('classifieds.title')}</Title>
        <View style={{ flexDirection: 'row', gap: 8, flexWrap: 'wrap' }}>
          <Button
            label={t('classifiedsMobile.newListingBtn')}
            onPress={() => router.push(status === 'signedIn' ? '/classifieds-new' : '/login')}
            testID="mobile-classifieds-new"
          />
          {status === 'signedIn' ? (
            <>
              <Button label={t('classifiedsMobile.myListingsBtn')} variant="outline" onPress={() => router.push('/my-listings')} />
              <Button label={t('classifiedsMobile.chatBtn')} variant="outline" onPress={() => router.push('/messages')} />
            </>
          ) : null}
        </View>
      </View>

      <Card accent={colors.vertical.classifieds}>
        <Field
          label={t('classifieds.nav')}
          value={input}
          onChangeText={setInput}
          placeholder={t('classifiedsMobile.searchPlaceholder')}
          testID="mobile-classifieds-search-input"
        />
        <Button
          label={t('classifiedsSearch.searchBtn')}
          onPress={() => setQuery(input.trim())}
          testID="mobile-classifieds-search-submit"
        />
      </Card>

      {categories.length > 0 ? (
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8 }}>
          <Button
            label={t('classifieds.allCategories')}
            variant={!categoryId ? 'primary' : 'outline'}
            onPress={() => setCategoryId(undefined)}
          />
          {categories.slice(0, 6).map((cat) => (
            <Button
              key={cat.id}
              label={cat.name}
              variant={categoryId === cat.id ? 'primary' : 'outline'}
              onPress={() => setCategoryId((cur) => (cur === cat.id ? undefined : cat.id))}
            />
          ))}
        </View>
      ) : null}

      {showcase.length > 0 ? (
        <Card accent={colors.warning} testID="mobile-classifieds-showcase">
          <Body>{t('ads.showcaseTitle')}</Body>
          {showcase.slice(0, 3).map((item) => (
            <View key={item.listingId} style={{ marginTop: 8, gap: 4 }}>
              <Body>{`[${t('ads.highlightBadge')}] ${item.title}`}</Body>
              <Body muted>
                {`${item.priceCents != null ? formatCents(item.priceCents) : t('classifieds.priceToAgree')} · ${item.district}`}
              </Body>
              <Button
                label={t('classifiedsMobile.openDetail')}
                variant="outline"
                onPress={() => router.push(`/classifieds/${item.slug}`)}
              />
            </View>
          ))}
        </Card>
      ) : null}

      {searchQuery.isLoading ? <Body muted>{t('common.loading')}</Body> : null}
      {searchQuery.isError ? <Body>{t('common.error')}</Body> : null}
      {!searchQuery.isLoading && (searchData?.hits.length ?? 0) === 0 ? <Body muted>{t('classifieds.empty')}</Body> : null}

      {(searchData?.hits ?? []).map((hit) => {
        const thumb = resolveMedia(hit.coverThumbUrl);
        return (
          <Card key={hit.id} testID="mobile-classifieds-hit">
            <View style={{ flexDirection: 'row', gap: 12, alignItems: 'center' }}>
              {thumb ? (
                <Image
                  source={{ uri: thumb }}
                  style={{ width: 72, height: 72, borderRadius: 8, backgroundColor: colors.surface.muted }}
                />
              ) : null}
              <View style={{ flex: 1, gap: 4 }}>
                <Body>{hit.isHighlighted ? `[${t('ads.highlightBadge')}] ${hit.title}` : hit.title}</Body>
                <Body>
                  {hit.priceCents != null ? formatCents(hit.priceCents) : t('classifieds.priceToAgree')}
                </Body>
                <Body muted>
                  {`${t(`classifieds.condition.${hit.condition}` as MessageKey)} · ${hit.district}, ${hit.city}/${hit.state}`}
                </Body>
              </View>
            </View>
            <Button
              label={t('classifiedsMobile.openDetail')}
              variant="outline"
              onPress={() => router.push(`/classifieds/${hit.slug}`)}
            />
          </Card>
        );
      })}
    </Screen>
  );
}
