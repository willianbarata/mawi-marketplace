'use client';

import { useEffect, useMemo, useState, type FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Card from '@mui/material/Card';
import CardContent from '@mui/material/CardContent';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { ApiError, AuthSession, type ClientApp, type TokenStore } from '@mawi-market/api-client';
import { t } from '@mawi-market/i18n';

const deviceKey = 'mawi-market.device-id';

// Provisório: token de renovação no localStorage. Vai para cookie httpOnly quando os portais tiverem BFF (SPEC-IDN-001).
function localStore(key: string): TokenStore {
  return {
    load: async () => localStorage.getItem(key),
    save: async (value) => (value ? localStorage.setItem(key, value) : localStorage.removeItem(key)),
  };
}

function deviceId(): string {
  let id = localStorage.getItem(deviceKey);
  if (!id) {
    id = crypto.randomUUID();
    localStorage.setItem(deviceKey, id);
  }
  return id;
}

export type PhoneSessionState = { status: 'loading' | 'signedOut' | 'signedIn'; session: AuthSession | null };

export interface PhoneSessionOptions {
  app: ClientApp;
  apiUrl: string;
  /** Loja em nome de quem o portal age (cabeçalho X-Seller-Id), quando houver. */
  getSellerId?: () => string | undefined;
}

/** Sessão real (login por telefone, SPEC-IDN-001) de um portal web, retomada ao abrir a página. */
export function usePhoneSession({ app, apiUrl, getSellerId }: PhoneSessionOptions): PhoneSessionState {
  const [status, setStatus] = useState<PhoneSessionState['status']>('loading');
  const session = useMemo(
    () =>
      typeof window === 'undefined'
        ? null
        : new AuthSession({
            app,
            deviceId: deviceId(),
            deviceName: navigator.userAgent.includes('Mobile') ? 'Navegador do celular' : 'Navegador do computador',
            platform: 'web',
            store: localStore(`mawi-market.${app}.refresh`),
            onChange: (signedIn) => setStatus(signedIn ? 'signedIn' : 'signedOut'),
          }),
    [app],
  );

  useEffect(() => {
    if (!session) return;
    session.attach(apiUrl, { getSellerId: getSellerId ?? (() => undefined) });
    void session.restore().then((ok) => setStatus(ok ? 'signedIn' : 'signedOut'));
  }, [session, apiUrl, getSellerId]);

  useEffect(() => {
    // Outro login (ex.: conta de demonstração) pode ter reconfigurado o cliente; ao entrar de verdade, volta para esta sessão.
    if (status === 'signedIn') session?.attach(apiUrl, { getSellerId: getSellerId ?? (() => undefined) });
  }, [status, session, apiUrl, getSellerId]);

  return { status, session };
}

function messageOf(error: unknown): string {
  return error instanceof ApiError ? error.message : t('common.error');
}

/** Telefone → código de 6 dígitos (SPEC-IDN-001 §6.6). Em desenvolvimento mostra o código do envio simulado. */
export function PhoneLoginCard({ session, apiUrl }: { session: AuthSession; apiUrl: string }) {
  const [phone, setPhone] = useState('');
  const [code, setCode] = useState('');
  const [step, setStep] = useState<'phone' | 'code'>('phone');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [devCode, setDevCode] = useState<string>();

  async function send(event?: FormEvent) {
    event?.preventDefault();
    setBusy(true);
    setError(undefined);
    try {
      await session.requestCode(phone);
      setStep('code');
      // Só em desenvolvimento: o envio é simulado e o código fica disponível na API.
      const dev = await fetch(`${apiUrl}/api/v1/dev/otp?phone=${encodeURIComponent(phone)}`).catch(() => null);
      setDevCode(dev?.ok ? ((await dev.json()) as { code: string }).code : undefined);
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  async function confirm(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(undefined);
    try {
      await session.verifyCode(phone, code);
    } catch (e) {
      setError(messageOf(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card variant="outlined">
      <CardContent>
        <Typography variant="h6" fontWeight={700} gutterBottom>
          {t('auth.title')}
        </Typography>
        {step === 'phone' ? (
          <Stack component="form" onSubmit={send} spacing={1.5}>
            <TextField label={t('auth.phone')} value={phone} onChange={(e) => setPhone(e.target.value)} inputMode="tel" autoComplete="tel" fullWidth />
            <Button type="submit" variant="contained" disabled={busy || phone.replace(/\D/g, '').length < 10}>
              {t('auth.sendCode')}
            </Button>
          </Stack>
        ) : (
          <Stack component="form" onSubmit={confirm} spacing={1.5}>
            <Typography color="text.secondary">{t('auth.codeSentWhatsApp', { phone })}</Typography>
            {devCode && <Alert severity="info">{t('auth.devCode', { code: devCode })}</Alert>}
            <TextField
              label={t('auth.code')}
              value={code}
              onChange={(e) => setCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
              inputMode="numeric"
              autoComplete="one-time-code"
              autoFocus
              fullWidth
            />
            <Button type="submit" variant="contained" disabled={busy || code.length !== 6}>
              {t('auth.confirm')}
            </Button>
            <Stack direction="row" spacing={1}>
              <Button size="small" onClick={() => setStep('phone')}>
                {t('auth.changePhone')}
              </Button>
              <Button size="small" onClick={() => void send()} disabled={busy}>
                {t('auth.resend')}
              </Button>
            </Stack>
          </Stack>
        )}
        {error && (
          <Alert severity="error" sx={{ mt: 1.5 }}>
            {error}
          </Alert>
        )}
      </CardContent>
    </Card>
  );
}
