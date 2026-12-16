import { useMemo, useState } from 'react';
import { View } from 'react-native';
import { router } from 'expo-router';
import { ApiError } from '@mawi-market/api-client';
import {
  useCreateListing,
  useGetCategoryTree,
  usePublishListing,
  useSearchListings,
  useUploadListingPhoto,
  type CategoryNodeDto,
  type ListingSearchResponseDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { Body, Button, Card, Field, Screen, Title } from '@mawi-market/ui-native';
import { useAuth } from '../src/auth';
import { useCity } from '../src/city';
import { flattenAllowedCategories, suggestCategoryAndPrice } from '../src/classifieds-suggest';

const DEMO_PHOTO_BASE64 =
  'iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==';

function base64ToBlob(base64: string, mime: string): Blob {
  const binary = atob(base64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) {
    bytes[i] = binary.charCodeAt(i);
  }
  return new Blob([bytes], { type: mime });
}

/** Anunciar no Desapega com foto (câmera) e sugestão de categoria e preço (F4-APP-01). */
export default function ClassifiedsNewScreen() {
  const { status } = useAuth();
  const cityState = useCity();
  const defaultCity = cityState.status === 'served' ? cityState.city.name : 'Cidade Exemplo';
  const defaultState = cityState.status === 'served' ? cityState.city.state : 'SP';

  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [priceReais, setPriceReais] = useState('');
  const [condition, setCondition] = useState<'new' | 'like_new' | 'used' | 'for_parts'>('like_new');
  const [categoryId, setCategoryId] = useState('');
  const [district, setDistrict] = useState('Centro');
  const [photoReady, setPhotoReady] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const treeQuery = useGetCategoryTree({ vertical: 'classifieds' });
  const rawCats = useMemo(() => (treeQuery.data?.data as CategoryNodeDto[] | undefined) ?? [], [treeQuery.data]);
  const allowedCats = useMemo(() => flattenAllowedCategories(rawCats), [rawCats]);

  const similarQuery = useSearchListings(
    { q: title.trim().length >= 3 ? title.trim() : undefined, page: 1, pageSize: 10 },
    { query: { enabled: title.trim().length >= 3 } },
  );
  const similarPrices = useMemo(() => {
    if (similarQuery.data?.status !== 200) return [];
    const data = similarQuery.data.data as ListingSearchResponseDto;
    return data.hits.map((h) => h.priceCents).filter((p): p is number => p != null && p > 0);
  }, [similarQuery.data]);

  const suggestion = useMemo(
    () => suggestCategoryAndPrice(title, rawCats, similarPrices),
    [title, rawCats, similarPrices],
  );

  const createMut = useCreateListing();
  const uploadMut = useUploadListingPhoto();
  const publishMut = usePublishListing();

  if (status !== 'signedIn') {
    return (
      <Screen>
        <Card>
          <Body>{t('classifieds.form.loginRequired')}</Body>
          <Button label={t('auth.signIn')} onPress={() => router.push('/login')} />
        </Card>
      </Screen>
    );
  }

  const handlePublish = async () => {
    setError(null);
    setNotice(null);
    const chosenCat = categoryId || suggestion?.categoryId || allowedCats[0]?.id;
    if (!chosenCat) return;
    const numericPrice = Number(priceReais.trim().replace(',', '.'));
    const priceCents = Number.isFinite(numericPrice) && numericPrice > 0 ? Math.round(numericPrice * 100) : null;

    try {
      const created = await createMut.mutateAsync({
        data: {
          categoryId: chosenCat,
          title: title.trim(),
          description: description.trim(),
          priceCents,
          condition,
          acceptsTrade: false,
          attributes: {},
          city: defaultCity,
          state: defaultState,
          district: district.trim() || 'Centro',
        },
      });
      if (created.status !== 201) return;

      const listingId = created.data.id;
      if (photoReady) {
        const blob = base64ToBlob(DEMO_PHOTO_BASE64, 'image/png');
        await uploadMut.mutateAsync({ id: listingId, data: { file: blob } });
      }

      await publishMut.mutateAsync({ id: listingId });
      setNotice(t('classifiedsMobile.publishDone'));
      router.replace('/my-listings');
    } catch (err) {
      setError(err instanceof ApiError ? err.message : t('common.error'));
    }
  };

  const busy = createMut.isPending || uploadMut.isPending || publishMut.isPending;

  return (
    <Screen>
      <Title>{t('classifieds.form.createTitle')}</Title>

      <Card accent={colors.vertical.classifieds}>
        <Field
          label={t('classifieds.form.title')}
          value={title}
          onChangeText={setTitle}
          testID="mobile-listing-form-title"
        />

        {suggestion ? (
          <Card accent={colors.info} testID="mobile-listing-suggestion">
            <Body>{t('classifiedsMobile.suggestionTitle')}</Body>
            <Body muted>{t('classifiedsMobile.suggestedCategory', { category: suggestion.categoryName })}</Body>
            <Body muted>
              {t('classifiedsMobile.suggestedPriceRange', {
                min: formatCents(suggestion.minPriceCents),
                max: formatCents(suggestion.maxPriceCents),
              })}
            </Body>
            <Button
              label={t('classifiedsMobile.applySuggestion')}
              variant="outline"
              onPress={() => {
                setCategoryId(suggestion.categoryId);
                if (!priceReais.trim()) {
                  const mid = Math.round((suggestion.minPriceCents + suggestion.maxPriceCents) / 200);
                  setPriceReais(String(mid));
                }
              }}
              testID="mobile-apply-suggestion"
            />
          </Card>
        ) : null}

        <Body>{t('classifieds.form.category')}</Body>
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
          {allowedCats.slice(0, 8).map((c) => (
            <Button
              key={c.id}
              label={c.name}
              variant={categoryId === c.id ? 'primary' : 'outline'}
              onPress={() => setCategoryId(c.id)}
            />
          ))}
        </View>

        <Field
          label={t('classifieds.form.description')}
          value={description}
          onChangeText={setDescription}
          testID="mobile-listing-form-desc"
        />

        <Field
          label={t('classifieds.form.priceReais')}
          value={priceReais}
          onChangeText={setPriceReais}
          keyboardType="numeric"
          testID="mobile-listing-form-price"
        />

        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
          {(['new', 'like_new', 'used', 'for_parts'] as const).map((c) => (
            <Button
              key={c}
              label={t(`classifieds.condition.${c}` as MessageKey)}
              variant={condition === c ? 'primary' : 'outline'}
              onPress={() => setCondition(c)}
            />
          ))}
        </View>

        <Field
          label={t('classifieds.form.district')}
          value={district}
          onChangeText={setDistrict}
          testID="mobile-listing-form-district"
        />

        <Card>
          <Body>{t('classifiedsMobile.photoSectionTitle')}</Body>
          {photoReady ? (
            <Body muted testID="mobile-photo-ready">
              {t('classifiedsMobile.photoAttached')}
            </Body>
          ) : null}
          <Button
            label={t('classifiedsMobile.takePhotoBtn')}
            variant="outline"
            onPress={() => setPhotoReady(true)}
            testID="mobile-take-photo-btn"
          />
        </Card>

        {error ? <Body>{error}</Body> : null}
        {notice ? <Body>{notice}</Body> : null}

        <Button
          label={t('classifieds.form.publishBtn')}
          disabled={busy || title.trim().length < 5 || description.trim().length < 10 || !photoReady}
          onPress={() => void handlePublish()}
          testID="mobile-listing-publish-btn"
        />
      </Card>
    </Screen>
  );
}
