'use client';

import { useState, type ReactNode } from 'react';
import CssBaseline from '@mui/material/CssBaseline';
import { ThemeProvider } from '@mui/material/styles';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { configureApiClient } from '@mawi-market/api-client';
import { createMawiTheme } from '@mawi-market/ui';
import { WebSessionProvider } from './WebSession';

const theme = createMawiTheme('light');

configureApiClient({ baseUrl: process.env.NEXT_PUBLIC_MARKET_API_URL ?? 'http://localhost:5180' });

export function Providers({ children }: { children: ReactNode }) {
  const [queryClient] = useState(() => new QueryClient({ defaultOptions: { queries: { staleTime: 30_000, retry: 1 } } }));
  return (
    <QueryClientProvider client={queryClient}>
      <ThemeProvider theme={theme}>
        <CssBaseline />
        <WebSessionProvider>{children}</WebSessionProvider>
      </ThemeProvider>
    </QueryClientProvider>
  );
}
