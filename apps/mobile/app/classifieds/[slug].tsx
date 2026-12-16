import { useState } from 'react';
import { Image, View } from 'react-native';
import { router, useLocalSearchParams } from 'expo-router';
import { ApiError, apiUrl } from '@mawi-market/api-client';
import {
  useAddListingFavorite,
  useGetPublicListing,
  useListMyFavoriteListings,
  useOpenConversation,
  useRemoveListingFavorite,
  type PublicListingDetailDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { Body, Button, Card, Screen, Title } from '@mawi-market/ui-native';
import { useAuth } from '../../src/auth';

function resolveMedia(path: string | null | undefined): string | undefined {
  if (!path) return undefined;
  return path.startsWith('http') ? path : apiUrl(path);
}

export default function ClassifiedsDetailScreen() {
  const { slug } = useLocalSearchParams<{ slug: string }>();
  const { status } = useAuth();
  const [error, setError] = useState<string | null>(null);

  const detailQuery = useGetPublicListing(slug ?? '', { query: { enabled: Boolean(slug) } });
  const listing = detailQuery.data?.status === 200 ? (detailQuery.data.data as PublicListingDetailDto) : undefined;

  const favsQuery = useListMyFavoriteListings({ query: { enabled: status === 'signedIn' } });
  const favs = favsQuery.data?.status === 200 ? favsQuery.data.data : [];
  const isFav = listing ? favs.some((f) => f.id === listing.id) : false;

  const addFavMut = useAddListingFavorite();
  const removeFavMut = useRemoveListingFavorite();
  const openChatMut = useOpenConversation();

  if (detailQuery.isLoading) {
    return (
      <Screen>
        <Body muted>{t('common.loading')}</Body>
      </Screen>
    );
  }

  if (!listing) {
    return (
      <Screen>
        <Body>{t('common.error')}</Body>
      </Screen>
    );
  }

  const cover = resolveMedia(listing.photos[0]?.url);

  const handleToggleFavorite = async () => {
    if (status !== 'signedIn') {
      router.push('/login');
      return;
    }
    setError(null);
    try {
      if (isFav) {
        await removeFavMut.mutateAsync({ listingId: listing.id });
      } else {
        await addFavMut.mutateAsync({ listingId: listing.id });
      }
      await favsQuery.refetch();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : t('common.error'));
    }
  };

  const handleStartChat = async () => {
    if (status !== 'signedIn') {
      router.push('/login');
      return;
    }
    setError(null);
    try {
      const res = await openChatMut.mutateAsync({ data: { listingId: listing.id, initialMessage: null } });
      if (res.status === 201) {
        router.push(`/messages/${res.data.id}`);
      }
    } catch (err) {
      setError(err instanceof ApiError ? err.message : t('common.error'));
    }
  };

  return (
    <Screen>
      {cover ? (
        <Image
          source={{ uri: cover }}
          style={{ width: '100%', height: 220, borderRadius: 12, backgroundColor: colors.surface.muted }}
        />
      ) : null}

      <Card accent={colors.vertical.classifieds}>
        <View testID="mobile-listing-title">
          <Title>{listing.title}</Title>
        </View>
        <View testID="mobile-listing-price">
          <Body>
            {listing.priceCents != null ? formatCents(listing.priceCents) : t('classifieds.priceToAgree')}
          </Body>
        </View>
        <Body muted>
          {`${listing.categoryName} · ${t(`classifieds.condition.${listing.condition}` as MessageKey)}`}
        </Body>
        <Body muted>{`${listing.district} · ${listing.city}/${listing.state}`}</Body>
        <Body muted>{t('classifieds.locationPrivacyNote')}</Body>
        <Body>{listing.description}</Body>

        {error ? <Body>{error}</Body> : null}

        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginTop: 8 }}>
          <Button
            label={t('classifiedsMobile.startChat')}
            onPress={() => void handleStartChat()}
            disabled={openChatMut.isPending}
            testID="mobile-listing-chat-btn"
          />
          <Button
            label={isFav ? t('classifiedsSearch.favoriteRemove') : t('classifiedsSearch.favoriteAdd')}
            variant="outline"
            onPress={() => void handleToggleFavorite()}
            disabled={addFavMut.isPending || removeFavMut.isPending}
            testID="mobile-listing-fav-btn"
          />
        </View>
      </Card>
    </Screen>
  );
}
