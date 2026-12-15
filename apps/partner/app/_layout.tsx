import { useState } from 'react';
import { Stack } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { t } from '@mawi-market/i18n';
import { SessionProvider } from '../src/session';

export default function RootLayout() {
  const [queryClient] = useState(() => new QueryClient({ defaultOptions: { queries: { staleTime: 30_000, retry: 1 } } }));
  return (
    <QueryClientProvider client={queryClient}>
      <SessionProvider>
        <StatusBar style="auto" />
        <Stack screenOptions={{ title: t('app.partner') }}>
          <Stack.Screen name="menu" options={{ title: t('catalog.partner.title') }} />
          <Stack.Screen name="orders" options={{ title: t('orders.title') }} />
        </Stack>
      </SessionProvider>
    </QueryClientProvider>
  );
}
