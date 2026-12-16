import { useState } from 'react';
import { View } from 'react-native';
import { router } from 'expo-router';
import { ApiError } from '@mawi-market/api-client';
import {
  useConfirmSimulatedAdPayment,
  useCreateAdOrder,
  useListMyListings,
  useMarkListingSold,
  usePauseListing,
  useResumeListing,
  type MyListingDto,
} from '@mawi-market/api-client/generated';
import { formatCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { colors } from '@mawi-market/tokens';
import { Body, Button, Card, Screen, Title } from '@mawi-market/ui-native';
import { useAuth } from '../src/auth';

export default function MyListingsMobileScreen() {
  const { status } = useAuth();
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const query = useListMyListings({ query: { enabled: status === 'signedIn' } });
  const listings = query.data?.status === 200 ? (query.data.data as MyListingDto[]) : [];

  const pauseMut = usePauseListing();
  const resumeMut = useResumeListing();
  const soldMut = useMarkListingSold();
  const createAdMut = useCreateAdOrder();
  const confirmAdMut = useConfirmSimulatedAdPayment();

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

  const run = async (fn: () => Promise<unknown>, successMsg: string) => {
    setError(null);
    setNotice(null);
    try {
      await fn();
      setNotice(successMsg);
      await query.refetch();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : t('common.error'));
    }
  };

  return (
    <Screen>
      <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
        <Title>{t('classifieds.mine.title')}</Title>
        <Button label={t('classifieds.newBtn')} onPress={() => router.push('/classifieds-new')} />
      </View>

      {error ? <Body>{error}</Body> : null}
      {notice ? <Body>{notice}</Body> : null}

      {query.isLoading ? <Body muted>{t('common.loading')}</Body> : null}
      {!query.isLoading && listings.length === 0 ? <Body muted>{t('classifieds.mine.empty')}</Body> : null}

      {listings.map((item) => (
        <Card key={item.id} accent={colors.vertical.classifieds} testID="mobile-my-listing">
          <Body>{item.title}</Body>
          <Body>
            {item.priceCents != null ? formatCents(item.priceCents) : t('classifieds.priceToAgree')}
          </Body>
          <Body muted>{t(`classifieds.status.${item.status}` as MessageKey)}</Body>

          <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginTop: 6 }}>
            {item.status === 'published' ? (
              <>
                <Button
                  label={t('classifieds.mine.pause')}
                  variant="outline"
                  onPress={() => void run(() => pauseMut.mutateAsync({ id: item.id }), t('classifieds.mine.actionDone'))}
                />
                <Button
                  label={t('classifieds.mine.markSold')}
                  variant="outline"
                  onPress={() =>
                    void run(
                      () => soldMut.mutateAsync({ id: item.id, data: { buyerAccountId: null } }),
                      t('classifieds.mine.actionDone'),
                    )
                  }
                />
                <Button
                  label={t('ads.boostShowcaseBtn', { price: formatCents(4990) })}
                  onPress={() =>
                    void run(async () => {
                      const order = await createAdMut.mutateAsync({
                        data: { packageCode: 'home_showcase', listingId: item.id },
                      });
                      if (order.status === 201) {
                        await confirmAdMut.mutateAsync({ orderId: order.data.id });
                      }
                    }, t('ads.boostActivated'))
                  }
                />
              </>
            ) : null}
            {item.status === 'paused' ? (
              <Button
                label={t('classifieds.mine.resume')}
                onPress={() => void run(() => resumeMut.mutateAsync({ id: item.id }), t('classifieds.mine.actionDone'))}
              />
            ) : null}
          </View>
        </Card>
      ))}
    </Screen>
  );
}
