import { useState } from 'react';
import { Stack } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { t } from '@mawi-market/i18n';
import { AuthProvider } from '../src/auth';
import { CityProvider } from '../src/city';

export default function RootLayout() {
  const [queryClient] = useState(() => new QueryClient({ defaultOptions: { queries: { staleTime: 30_000, retry: 1 } } }));
  return (
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <CityProvider>
          <StatusBar style="auto" />
          <Stack screenOptions={{ title: t('app.name') }}>
            <Stack.Screen name="login" options={{ title: t('auth.title') }} />
            <Stack.Screen name="not-served" options={{ title: t('geo.notServed.title') }} />
            <Stack.Screen name="addresses" options={{ title: t('geo.addresses.title') }} />
            <Stack.Screen name="store/[slug]" options={{ title: t('catalog.public.title') }} />
            <Stack.Screen name="stores" options={{ title: t('verticals.stores') }} />
            <Stack.Screen name="product/[sellerSlug]/[productSlug]" options={{ title: t('market.storeProductsTitle') }} />
            <Stack.Screen name="market-cart" options={{ title: t('market.cartTitle') }} />
            <Stack.Screen name="checkout/[id]" options={{ title: t('market.checkoutTitle') }} />
            <Stack.Screen name="cart" options={{ title: t('cart.title') }} />
            <Stack.Screen name="orders" options={{ title: t('myOrders.title') }} />
            <Stack.Screen name="order/[id]" options={{ title: t('nav.orders') }} />
            <Stack.Screen name="notifications" options={{ title: t('notifications.title') }} />
            <Stack.Screen name="classifieds" options={{ title: t('classifieds.title') }} />
            <Stack.Screen name="classifieds/[slug]" options={{ title: t('classifieds.nav') }} />
            <Stack.Screen name="classifieds-new" options={{ title: t('classifieds.form.createTitle') }} />
            <Stack.Screen name="my-listings" options={{ title: t('classifieds.mine.title') }} />
            <Stack.Screen name="messages" options={{ title: t('chat.inboxTitle') }} />
            <Stack.Screen name="messages/[id]" options={{ title: t('chat.nav') }} />
          </Stack>
        </CityProvider>
      </AuthProvider>
    </QueryClientProvider>
  );
}
