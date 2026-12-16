'use client';

import { createContext, useContext, useEffect, type ReactNode } from 'react';
import Link from 'next/link';
import AppBar from '@mui/material/AppBar';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Container from '@mui/material/Container';
import Stack from '@mui/material/Stack';
import Toolbar from '@mui/material/Toolbar';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { type AuthSession } from '@mawi-market/api-client';
import { useGetCart, useGetMarketCart, type CartDto, type MarketCartDto } from '@mawi-market/api-client/generated';
import { t } from '@mawi-market/i18n';
import { configureRealtime } from '@mawi-market/realtime';
import { usePhoneSession } from '@mawi-market/ui';

const apiUrl = process.env.NEXT_PUBLIC_MARKET_API_URL ?? 'http://localhost:5180';

interface WebSessionValue {
  status: 'loading' | 'signedOut' | 'signedIn';
  session: AuthSession | null;
  apiUrl: string;
}

const WebSessionContext = createContext<WebSessionValue>({
  status: 'loading',
  session: null,
  apiUrl,
});

export function useWebSession(): WebSessionValue {
  return useContext(WebSessionContext);
}

/** Sessão do consumidor e cabeçalho global do site MAWI (SPEC-WEB-001). */
export function WebSessionProvider({ children }: { children: ReactNode }) {
  const { status, session } = usePhoneSession({ app: 'consumer', apiUrl });

  useEffect(() => {
    if (!session) return;
    configureRealtime({ baseUrl: apiUrl, getAccessToken: () => session.getAccessToken() });
  }, [session]);

  return (
    <WebSessionContext.Provider value={{ status, session, apiUrl }}>
      <WebHeader />
      <Box component="main">{children}</Box>
    </WebSessionContext.Provider>
  );
}

function WebHeader() {
  const queryClient = useQueryClient();
  const { status, session } = useWebSession();
  const cart = useGetCart({ query: { enabled: status === 'signedIn', retry: false } });
  const itemCount = cart.data?.status === 200 ? (cart.data.data as CartDto).itemCount : 0;
  const marketCart = useGetMarketCart({ query: { enabled: status === 'signedIn', retry: false } });
  const marketCount = marketCart.data?.status === 200 ? (marketCart.data.data as MarketCartDto).itemCount : 0;

  return (
    <AppBar position="sticky" color="default" elevation={0} sx={{ borderBottom: 1, borderColor: 'divider' }}>
      <Container maxWidth="md">
        <Toolbar disableGutters sx={{ justifyContent: 'space-between', gap: 1 }}>
          <Typography
            component={Link}
            href="/"
            variant="h6"
            fontWeight={800}
            color="primary"
            sx={{ textDecoration: 'none' }}
          >
            {t('app.name')}
          </Typography>
          <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap">
            <Button component={Link} href="/desapega" size="small" data-testid="nav-classifieds">
              {t('classifieds.nav')}
            </Button>
            <Button component={Link} href="/busca" size="small" data-testid="nav-search">
              {t('search.nav')}
            </Button>
            {status === 'signedIn' ? (
              <>
                <Button component={Link} href="/meus-anuncios" size="small" data-testid="nav-my-listings">
                  {t('classifieds.myListingsNav')}
                </Button>
                <Button component={Link} href="/mensagens" size="small" data-testid="nav-chat">
                  {t('chat.nav')}
                </Button>
                <Button component={Link} href="/sacola" size="small" variant={itemCount > 0 ? 'contained' : 'text'} data-testid="nav-cart">
                  {itemCount > 0 ? t('web.nav.cartCount', { count: itemCount }) : t('web.nav.cart')}
                </Button>
                {marketCount > 0 && (
                  <Button component={Link} href="/sacola-lojas" size="small" variant="contained" color="secondary" data-testid="nav-market-cart">
                    {t('market.navCart', { count: marketCount })}
                  </Button>
                )}
                <Button component={Link} href="/pedidos" size="small" data-testid="nav-orders">
                  {t('web.nav.orders')}
                </Button>
                <Button
                  size="small"
                  variant="outlined"
                  onClick={() => {
                    void session?.signOut().then(() => queryClient.clear());
                  }}
                >
                  {t('web.nav.signOut')}
                </Button>
              </>
            ) : (
              <Button component={Link} href="/entrar" size="small" variant="contained" data-testid="nav-sign-in">
                {t('web.nav.signIn')}
              </Button>
            )}
          </Stack>
        </Toolbar>
      </Container>
    </AppBar>
  );
}
