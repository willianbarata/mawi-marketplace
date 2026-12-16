import { View } from 'react-native';
import { router } from 'expo-router';
import { useQueryClient } from '@tanstack/react-query';
import { useGetCategoryTree, useGetMe, type CategoryNodeDto } from '@mawi-market/api-client/generated';
import { colors } from '@mawi-market/tokens';
import { t, type MessageKey } from '@mawi-market/i18n';
import { Body, Button, Card, Screen, Title } from '@mawi-market/ui-native';
import { clearDevicePushToken, useAuth } from '../src/auth';
import { useCity } from '../src/city';

// Ordem das verticais: ADR-006 (Entrega → Lojas → Desapega).
const verticals: { key: 'delivery' | 'stores' | 'classifieds'; description: MessageKey }[] = [
  { key: 'delivery', description: 'home.delivery' },
  { key: 'stores', description: 'home.stores' },
  { key: 'classifieds', description: 'home.classifieds' },
];

function Greeting() {
  const { session, deviceId } = useAuth();
  const queryClient = useQueryClient();
  const me = useGetMe();
  const name = me.data?.data.name;
  return (
    <View style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8 }}>
      <Body>{name ? t('auth.welcome', { name }) : t('auth.welcomeNoName')}</Body>
      <Button
        label={t('auth.signOut')}
        onPress={() => {
          void (async () => {
            if (deviceId) await clearDevicePushToken(deviceId);
            await session.signOut();
            queryClient.clear();
          })();
        }}
      />
    </View>
  );
}

/** Cidade do usuário (CA-GEO-03): atendida, ainda não atendida ou a escolher. */
function CityBanner() {
  const city = useCity();
  if (city.status === 'locating') return <Body muted>{t('geo.notServed.locating')}</Body>;
  if (city.status === 'served') return <Body muted>{t('geo.notServed.served', { city: `${city.city.name}/${city.city.state}` })}</Body>;
  return (
    <Card accent={colors.warning}>
      <Body>{city.status === 'notServed' ? t('geo.notServed.notHere') : t('geo.notServed.locationDenied')}</Body>
      <Button label={city.status === 'notServed' ? t('geo.notServed.seeOptions') : t('geo.notServed.pick')} onPress={() => router.push('/not-served')} testID="city-options" />
    </Card>
  );
}

/** Categorias da Entrega na home da vertical (SPEC-TAX-001 §6.6). */
function DeliveryCategories() {
  const tree = useGetCategoryTree({ vertical: 'delivery' });
  const nodes = (tree.data?.data as CategoryNodeDto[] | undefined) ?? [];
  if (nodes.length === 0) return null;
  return (
    <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8 }} testID="delivery-categories">
      {nodes.flatMap((n) => [n, ...(n.children as CategoryNodeDto[])]).filter((n) => n.children.length === 0).map((n) => (
        <Body key={n.id} muted>{`• ${n.name}`}</Body>
      ))}
    </View>
  );
}

export default function Home() {
  const { status } = useAuth();
  return (
    <Screen>
      {status === 'signedIn' ? <Greeting /> : null}
      {status === 'signedOut' ? <Button label={t('auth.signIn')} onPress={() => router.push('/login')} testID="sign-in" /> : null}
      <CityBanner />
      {status === 'signedIn' ? <Button label={t('geo.addresses.title')} onPress={() => router.push('/addresses')} testID="my-addresses" /> : null}
      {status === 'signedIn' ? <Button label={t('myOrders.title')} onPress={() => router.push('/orders')} testID="my-orders" /> : null}
      {status === 'signedIn' ? <Button label={t('notifications.title')} onPress={() => router.push('/notifications')} testID="my-notifications" /> : null}
      <Title>{t('home.headline')}</Title>
      {verticals.map((v) => (
        <Card key={v.key} accent={colors.vertical[v.key]}>
          <Body>{t(`verticals.${v.key}`)}</Body>
          <Body muted>{t(v.description)}</Body>
          {v.key === 'delivery' ? <DeliveryCategories /> : null}
          {v.key === 'stores' ? (
            <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginTop: 4 }}>
              <Button label={t('market.exploreStores')} onPress={() => router.push('/stores')} testID="open-stores-tab" />
              {status === 'signedIn' ? (
                <Button label={t('market.cartTitle')} variant="outline" onPress={() => router.push('/market-cart')} testID="home-market-cart" />
              ) : null}
            </View>
          ) : null}
          {v.key === 'classifieds' ? (
            <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginTop: 4 }}>
              <Button
                label={t('classifiedsMobile.exploreBtn')}
                onPress={() => router.push('/classifieds')}
                testID="open-classifieds-tab"
              />
              {status === 'signedIn' ? (
                <>
                  <Button
                    label={t('classifiedsMobile.newListingBtn')}
                    variant="outline"
                    onPress={() => router.push('/classifieds-new')}
                    testID="home-classifieds-new"
                  />
                  <Button
                    label={t('classifiedsMobile.myListingsBtn')}
                    variant="outline"
                    onPress={() => router.push('/my-listings')}
                    testID="home-my-listings"
                  />
                  <Button
                    label={t('classifiedsMobile.chatBtn')}
                    variant="outline"
                    onPress={() => router.push('/messages')}
                    testID="home-chat-inbox"
                  />
                </>
              ) : null}
            </View>
          ) : null}
        </Card>
      ))}
    </Screen>
  );
}
