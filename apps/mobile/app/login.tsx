import { useState } from 'react';
import { router } from 'expo-router';
import { ApiError } from '@mawi-market/api-client';
import { t } from '@mawi-market/i18n';
import { Body, Button, Field, Screen, Title } from '@mawi-market/ui-native';
import { apiUrl, useAuth } from '../src/auth';

/** Telefone → código de 6 dígitos (SPEC-IDN-001 §6.6). Primeira vez: pede o nome. */
export default function Login() {
  const { session } = useAuth();
  const [phone, setPhone] = useState('');
  const [code, setCode] = useState('');
  const [step, setStep] = useState<'phone' | 'code'>('phone');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [devCode, setDevCode] = useState<string>();

  async function send() {
    setBusy(true);
    setError(undefined);
    try {
      await session.requestCode(phone);
      setStep('code');
      // Só em desenvolvimento: o envio é simulado e o código fica disponível na API.
      const dev = await fetch(`${apiUrl}/api/v1/dev/otp?phone=${encodeURIComponent(phone)}`).catch(() => null);
      setDevCode(dev?.ok ? ((await dev.json()) as { code: string }).code : undefined);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  async function confirm() {
    setBusy(true);
    setError(undefined);
    try {
      await session.verifyCode(phone, code);
      if (router.canGoBack()) router.back();
      else router.replace('/');
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Screen>
      <Title>{t('auth.title')}</Title>
      {step === 'phone' ? (
        <>
          <Field label={t('auth.phone')} value={phone} onChangeText={setPhone} keyboardType="phone-pad" autoComplete="tel" testID="phone" />
          <Button label={t('auth.sendCode')} onPress={() => void send()} disabled={busy || phone.replace(/\D/g, '').length < 10} testID="send-code" />
        </>
      ) : (
        <>
          <Body muted>{t('auth.codeSentWhatsApp', { phone })}</Body>
          {devCode ? <Body>{t('auth.devCode', { code: devCode })}</Body> : null}
          <Field
            label={t('auth.code')}
            value={code}
            onChangeText={(v) => setCode(v.replace(/\D/g, '').slice(0, 6))}
            keyboardType="number-pad"
            autoComplete="one-time-code"
            textContentType="oneTimeCode"
            autoFocus
            testID="code"
          />
          <Button label={t('auth.confirm')} onPress={() => void confirm()} disabled={busy || code.length !== 6} testID="confirm" />
          <Button label={t('auth.changePhone')} onPress={() => setStep('phone')} />
        </>
      )}
      {error ? <Body>{error}</Body> : null}
    </Screen>
  );
}
