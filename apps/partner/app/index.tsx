import { useState } from 'react';
import { Pressable } from 'react-native';
import { router } from 'expo-router';
import { ApiError } from '@mawi-market/api-client';
import { createSeller, getListMySellersQueryKey, useListMySellers, type MySellerDto } from '@mawi-market/api-client/generated';
import { useQueryClient } from '@tanstack/react-query';
import { t, type MessageKey } from '@mawi-market/i18n';
import { Body, Button, Card, Field, Screen, Title } from '@mawi-market/ui-native';
import { apiUrl, useSession } from '../src/session';

/** Entrada do MAWI Parceiro: login por telefone (SPEC-IDN-001) e escolha da loja. */
export default function Home() {
  const { status } = useSession();
  if (status === 'loading') return null;
  return status === 'signedIn' ? <Stores /> : <Login />;
}

function Stores() {
  const { chooseSeller, signOut } = useSession();
  const queryClient = useQueryClient();
  const sellers = useListMySellers();
  const list = (sellers.data?.data as MySellerDto[] | undefined) ?? [];
  return (
    <Screen>
      <Title>{t('catalog.partner.chooseStore')}</Title>
      {sellers.isSuccess && list.length === 0 ? (
        <CreateStore onCreated={async () => queryClient.invalidateQueries({ queryKey: getListMySellersQueryKey() })} />
      ) : null}
      {list.map((s) => (
        <Pressable
          key={s.id}
          accessibilityRole="button"
          testID={`store-${s.id}`}
          onPress={() => {
            chooseSeller(s.id);
            router.push(s.status === 'approved' ? '/orders' : '/menu');
          }}
        >
          <Card>
            <Body>{s.tradeName}</Body>
            <Body muted>{`${t(`store.roles.${s.role}` as MessageKey)} · ${t(`store.statusShort.${s.status}` as MessageKey)}`}</Body>
          </Card>
        </Pressable>
      ))}
      <Button label={t('auth.signOut')} onPress={() => void signOut()} testID="sign-out" />
    </Screen>
  );
}

function CreateStore({ onCreated }: { onCreated: () => Promise<unknown> }) {
  const [cnpj, setCnpj] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const digits = cnpj.replace(/\D/g, '');

  async function submit() {
    setBusy(true);
    setError(undefined);
    try {
      const response = await createSeller({ cnpj: digits });
      if (response.status !== 201) throw new Error(t('catalog.partner.createStoreError'));
      await onCreated();
      setCnpj('');
    } catch (e) {
      setError(e instanceof ApiError ? e.message : e instanceof Error ? e.message : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <Body>{t('catalog.partner.noStores')}</Body>
      <Body muted>{t('catalog.partner.createStoreHelp')}</Body>
      <Field
        label={t('catalog.partner.cnpjLabel')}
        value={cnpj}
        onChangeText={setCnpj}
        keyboardType="number-pad"
        maxLength={18}
        testID="create-store-cnpj"
      />
      <Button
        label={t('catalog.partner.createStore')}
        onPress={() => void submit()}
        disabled={busy || digits.length !== 14}
        testID="create-store-submit"
      />
      {error ? <Body>{error}</Body> : null}
    </Card>
  );
}

function Login() {
  const { session } = useSession();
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
      setError(e instanceof ApiError ? e.message : `${t('common.error')} (API: ${apiUrl})`);
    } finally {
      setBusy(false);
    }
  }

  async function confirm() {
    setBusy(true);
    setError(undefined);
    try {
      await session.verifyCode(phone, code);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Screen>
      <Title>{t('app.partner')}</Title>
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
