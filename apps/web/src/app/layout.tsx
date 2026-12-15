import type { Metadata, Viewport } from 'next';
import type { ReactNode } from 'react';
import { AppRouterCacheProvider } from '@mui/material-nextjs/v15-appRouter';
import { t } from '@mawi-market/i18n';
import { SITE_URL } from '../lib/server-api';
import { Providers } from './Providers';

export const metadata: Metadata = {
  metadataBase: new URL(SITE_URL),
  title: {
    default: `${t('app.name')} — ${t('web.homeTitle')}`,
    template: `%s | ${t('app.name')}`,
  },
  description: t('web.homeDescription'),
  openGraph: {
    siteName: t('app.name'),
    locale: 'pt_BR',
    type: 'website',
  },
};

export const viewport: Viewport = { width: 'device-width', initialScale: 1 };

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="pt-BR">
      <body>
        <AppRouterCacheProvider>
          <Providers>{children}</Providers>
        </AppRouterCacheProvider>
      </body>
    </html>
  );
}
