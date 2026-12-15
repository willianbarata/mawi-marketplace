'use client';

import { useEffect, useState, type FormEvent } from 'react';
import Button from '@mui/material/Button';
import Checkbox from '@mui/material/Checkbox';
import Container from '@mui/material/Container';
import FormControlLabel from '@mui/material/FormControlLabel';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQueryClient } from '@tanstack/react-query';
import type { AuthSession } from '@mawi-market/api-client';
import {
  getGetMeQueryKey,
  getGetNotificationPreferencesQueryKey,
  getListMySessionsQueryKey,
  revokeMySession,
  updateMe,
  updateNotificationPreferences,
  useGetMe,
  useGetNotificationPreferences,
  useListMySessions,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';
import { configureRealtime } from '@mawi-market/realtime';
import { usePhoneSession } from '@mawi-market/ui';
import { apiUrl } from './DemoLogin';
import { phoneSellerId, StorePortal } from './StorePortal';

const k = (key: string) => key as MessageKey;

/** Sessão do Portal do Parceiro: o token traz as lojas da conta e cada chamada vai em nome da loja escolhida. */
export function usePartnerSession() {
  const result = usePhoneSession({ app: 'partner', apiUrl, getSellerId: phoneSellerId });
  useEffect(() => {
    if (!result.session) return;
    configureRealtime({
      baseUrl: apiUrl,
      getAccessToken: () => result.session!.getAccessToken(),
    });
  }, [result.session]);
  return result;
}

/** Minha conta: nome, aparelhos conectados (CA-IDN-05) e sair. */
export function AccountPanel({ session }: { session: AuthSession }) {
  const queryClient = useQueryClient();
  const me = useGetMe();
  const sessions = useListMySessions();
  const [name, setName] = useState('');

  const account = me.data?.data;
  const devices = sessions.data?.data ?? [];

  async function saveName(event: FormEvent) {
    event.preventDefault();
    await updateMe({ name, email: account?.email ?? null, birthDate: account?.birthDate ?? null });
    await queryClient.invalidateQueries({ queryKey: getGetMeQueryKey() });
  }

  async function end(id: string) {
    await revokeMySession(id);
    await queryClient.invalidateQueries({ queryKey: getListMySessionsQueryKey() });
  }

  async function signOut() {
    await session.signOut();
    queryClient.clear();
  }

  if (!account) return null;

  return (
    <Container maxWidth="md" sx={{ py: 4 }}>
      <Stack spacing={2}>
        <Typography variant="h4" component="h1" fontWeight={800}>
          {account.name ? t('auth.welcome', { name: account.name }) : t('auth.welcomeNoName')}
        </Typography>
        <Typography color="text.secondary">{account.phone}</Typography>
        {!account.name && (
          <Stack component="form" onSubmit={saveName} direction="row" spacing={1}>
            <TextField label={t('auth.askName')} value={name} onChange={(e) => setName(e.target.value)} fullWidth />
            <Button type="submit" variant="contained" disabled={!name.trim()}>
              {t('common.save')}
            </Button>
          </Stack>
        )}
        <StorePortal session={session} />
        <NotificationPreferencesSection />
        <Typography variant="h6" fontWeight={700}>
          {t('auth.devices')}
        </Typography>
        <List disablePadding>
          {devices.map((d) => (
            <ListItem
              key={d.id}
              divider
              secondaryAction={
                d.current ? undefined : (
                  <Button size="small" onClick={() => void end(d.id)}>
                    {t('auth.endSession')}
                  </Button>
                )
              }
            >
              <ListItemText
                primary={`${d.deviceName ?? d.platform ?? d.app}${d.current ? ` (${t('auth.thisDevice')})` : ''}`}
                secondary={`${d.app} · ${new Date(d.lastSeenAt).toLocaleString('pt-BR')}`}
              />
            </ListItem>
          ))}
        </List>
        <Button variant="outlined" onClick={() => void signOut()}>
          {t('auth.signOut')}
        </Button>
      </Stack>
    </Container>
  );
}

/** Preferências de push transacional (SPEC-RT-001 RN-RT-04). */
function NotificationPreferencesSection() {
  const queryClient = useQueryClient();
  const prefs = useGetNotificationPreferences();
  const items = prefs.data?.data ?? [];
  if (items.length === 0) return null;

  async function toggle(type: string, enabled: boolean) {
    await updateNotificationPreferences({ preferences: [{ type, enabled }] });
    await queryClient.invalidateQueries({ queryKey: getGetNotificationPreferencesQueryKey() });
  }

  return (
    <Stack spacing={0.5}>
      <Typography variant="h6" fontWeight={700}>
        {t('notifications.title')}
      </Typography>
      <Typography variant="body2" color="text.secondary">
        {t('notifications.help')}
      </Typography>
      {items.map((item) => (
        <FormControlLabel
          key={item.type}
          control={
            <Checkbox
              checked={item.enabled}
              disabled={!item.canDisable}
              onChange={(e) => void toggle(item.type, e.target.checked)}
            />
          }
          label={
            item.canDisable
              ? t(k(`notifications.types.${item.type}`))
              : `${t(k(`notifications.types.${item.type}`))} (${t('notifications.required')})`
          }
        />
      ))}
    </Stack>
  );
}
