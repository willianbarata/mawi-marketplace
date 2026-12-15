'use client';

import { useEffect, useState, type ReactNode } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardActionArea from '@mui/material/CardActionArea';
import CardContent from '@mui/material/CardContent';
import Container from '@mui/material/Container';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import { configureApiClient } from '@mawi-market/api-client';
import { t } from '@mawi-market/i18n';

export const apiUrl = process.env.NEXT_PUBLIC_MARKET_API_URL ?? 'http://localhost:5180';
const storageKey = 'mawi-market.demo-login';

// Configurado antes de a tela filha montar (os efeitos dos filhos rodam antes dos do pai).
let activeSellerId: string | undefined;

interface Seller {
  id: string;
  name: string;
}
interface Account {
  name: string;
  email: string;
  role: string;
  sellers: Seller[];
}
interface Session {
  accessToken: string;
  name: string;
  email: string;
  sellers: Seller[];
}

/**
 * Login de DEMONSTRAÇÃO (F0): escolhe uma conta fictícia, sem senha (POST /api/v1/dev/token?email=).
 * Some quando o módulo identity (F1-BE-01) trouxer login de verdade.
 */
export function DemoLogin({
  children,
  header,
}: {
  children: (session: { name: string; seller: Seller }) => ReactNode;
  header?: ReactNode;
}) {
  const queryClient = useQueryClient();
  const [accounts, setAccounts] = useState<Account[]>([]);
  const [session, setSession] = useState<Session | null>(null);
  const [sellerId, setSellerId] = useState<string>('');
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    fetch(`${apiUrl}/api/v1/dev/accounts`)
      .then((r) => r.json() as Promise<Account[]>)
      .then(setAccounts)
      .catch(() => setFailed(true));
    const saved = localStorage.getItem(storageKey);
    if (saved) void login(saved);
  }, []);

  async function login(email: string) {
    const response = await fetch(`${apiUrl}/api/v1/dev/token?email=${encodeURIComponent(email)}`, { method: 'POST' });
    if (!response.ok) return setFailed(true);
    const next = (await response.json()) as Session;
    localStorage.setItem(storageKey, email);
    activeSellerId = next.sellers[0]?.id;
    configureApiClient({ baseUrl: apiUrl, getAccessToken: () => next.accessToken, getSellerId: () => activeSellerId });
    setSession(next);
    setSellerId(activeSellerId ?? '');
  }

  function logout() {
    localStorage.removeItem(storageKey);
    activeSellerId = undefined;
    setSession(null);
    queryClient.clear();
  }

  function switchSeller(id: string) {
    activeSellerId = id;
    queryClient.clear();
    setSellerId(id);
  }

  if (failed) return <Alert severity="error">{t('common.error')} (a API está rodando em {apiUrl}?)</Alert>;

  if (!session) {
    return (
      <Container maxWidth="sm" sx={{ py: 4 }}>
        <Typography variant="h4" component="h1" fontWeight={800}>
          {t('app.partner')}
        </Typography>
        {header && <Stack sx={{ my: 2 }}>{header}</Stack>}
        <Typography color="text.secondary" sx={{ mb: 2 }}>
          {header ? `${t('auth.orDemo')}. ` : ''}
          {t('demo.pickAccount')}
        </Typography>
        <Stack spacing={1.5}>
          {accounts.map((a) => (
            <Card key={a.email} variant="outlined">
              <CardActionArea onClick={() => void login(a.email)}>
                <CardContent>
                  <Typography fontWeight={700}>{a.name}</Typography>
                  <Typography variant="body2" color="text.secondary">
                    {a.email} · {a.role}
                  </Typography>
                  {a.sellers.length > 0 && <Typography variant="body2">{a.sellers.map((s) => s.name).join(', ')}</Typography>}
                </CardContent>
              </CardActionArea>
            </Card>
          ))}
        </Stack>
      </Container>
    );
  }

  const seller = session.sellers.find((s) => s.id === sellerId);
  return (
    <>
      <Container maxWidth="sm" sx={{ pt: 3 }}>
        <Stack direction="row" spacing={1.5} alignItems="center" justifyContent="space-between">
          <Typography variant="body2" color="text.secondary">
            {session.name}
          </Typography>
          <Stack direction="row" spacing={1} alignItems="center">
            {session.sellers.length > 1 && (
              <TextField select size="small" label={t('demo.company')} value={sellerId} onChange={(e) => switchSeller(e.target.value)}>
                {session.sellers.map((s) => (
                  <MenuItem key={s.id} value={s.id}>
                    {s.name}
                  </MenuItem>
                ))}
              </TextField>
            )}
            <Button size="small" onClick={logout}>
              {t('demo.logout')}
            </Button>
          </Stack>
        </Stack>
      </Container>
      {seller ? (
        children({ name: session.name, seller })
      ) : (
        <Container maxWidth="sm" sx={{ py: 3 }}>
          <Alert severity="info">{t('demo.noCompany')}</Alert>
        </Container>
      )}
    </>
  );
}
