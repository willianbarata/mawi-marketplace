import { useEffect, useState } from 'react';
import { Linking, Platform, Pressable, ScrollView, View } from 'react-native';
import * as ImagePicker from 'expo-image-picker';
import * as Location from 'expo-location';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  checkCustomerDocument,
  confirmCylinder,
  confirmDelivery,
  getListMyDeliveriesQueryKey,
  sendCourierPosition,
  startDelivery,
  uploadDeliveryProofPhoto,
  useListMyDeliveries,
  useListMySellers,
  type CourierDeliveryDto,
  type MySellerDto,
} from '@mawi-market/api-client/generated';
import { formatCents, formatPhone } from '@mawi-market/domain-ts';
import { colors } from '@mawi-market/tokens';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useRealtime } from '@mawi-market/realtime';
import { Body, Button, Card, Field, Screen, Title } from '@mawi-market/ui-native';
import { HistoryTab, NetworkTab, OnboardingTab, WalletTab } from '../src/NetworkCourierView';
import { apiUrl, useSession } from '../src/session';

const k = (key: string) => key as MessageKey;
const message = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));

type CourierTab = 'network' | 'onboarding' | 'history' | 'wallet' | 'own';

/** MAWI Entregador completo (SPEC-DLV-001 + SPEC-LOG-001/002/003 / F5-APP-01): Rede MAWI, cadastro/docs, histórico, carteira/Pix e loja própria. */
export default function CourierHome() {
  const { status, sellerId, signOut } = useSession();
  const [activeTab, setActiveTab] = useState<CourierTab>('network');
  if (status === 'loading') return null;
  if (status !== 'signedIn') return <Login />;

  return (
    <Screen>
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
        {(['network', 'onboarding', 'history', 'wallet', 'own'] as const).map((tab) => (
          <Button
            key={tab}
            label={t(k(`courierNet.tabs.${tab}`))}
            variant={activeTab === tab ? 'primary' : 'outline'}
            testID={`tab-${tab}`}
            onPress={() => setActiveTab(tab)}
          />
        ))}
        <Button label={t('auth.signOut')} variant="outline" onPress={() => void signOut()} />
      </View>
      <View style={{ flex: 1 }}>
        {activeTab === 'network' ? <NetworkTab /> : null}
        {activeTab === 'onboarding' ? <OnboardingTab /> : null}
        {activeTab === 'history' ? <HistoryTab /> : null}
        {activeTab === 'wallet' ? <WalletTab /> : null}
        {activeTab === 'own' ? (sellerId ? <Deliveries /> : <Stores />) : null}
      </View>
    </Screen>
  );
}

function Stores() {
  const { chooseSeller, signOut } = useSession();
  const sellers = useListMySellers();
  const list = ((sellers.data?.data as MySellerDto[] | undefined) ?? []).filter((s) => s.role === 'courier');
  return (
    <Screen>
      <Title>{t('courierApp.store')}</Title>
      {sellers.isSuccess && list.length === 0 ? <Body muted>{t('catalog.partner.noStores')}</Body> : null}
      {list.map((s) => (
        <Pressable key={s.id} accessibilityRole="button" testID={`store-${s.id}`} onPress={() => chooseSeller(s.id)}>
          <Card>
            <Body>{s.tradeName}</Body>
          </Card>
        </Pressable>
      ))}
      <Button label={t('auth.signOut')} onPress={() => void signOut()} />
    </Screen>
  );
}

function Deliveries() {
  const { chooseSeller } = useSession();
  const rt = useRealtime({
    group: { kind: 'courier' },
    invalidate: [getListMyDeliveriesQueryKey()],
  });
  const deliveries = useListMyDeliveries({ query: { refetchInterval: rt.pollInterval(10_000) } });
  const list = (deliveries.data?.data as CourierDeliveryDto[] | undefined) ?? [];
  const onTheWay = list.filter((d) => d.status === 'on_the_way');
  usePositionSharing(onTheWay.map((d) => d.id));

  return (
    <Screen>
      <Title>{t('courierApp.title')}</Title>
      {deliveries.isSuccess && list.length === 0 ? <Body muted>{t('courierApp.empty')}</Body> : null}
      {onTheWay.length > 0 ? <Body muted>{t('courierApp.sharePosition')}</Body> : null}
      <ScrollView contentContainerStyle={{ gap: 12 }}>
        {list.map((d) => (
          <DeliveryCard key={d.id} delivery={d} />
        ))}
      </ScrollView>
      <Button label={t('catalog.partner.chooseStore')} onPress={() => chooseSeller(undefined)} />
    </Screen>
  );
}

/** Posição a cada 10 s só enquanto há entrega em andamento (RN-DLV1-03, LGPD). */
function usePositionSharing(deliveryIds: string[]) {
  const key = deliveryIds.join(',');
  useEffect(() => {
    if (!key) return;
    let stopped = false;
    const ids = key.split(',');
    const tick = async () => {
      const permission = await Location.requestForegroundPermissionsAsync();
      if (!permission.granted || stopped) return;
      const position = await Location.getCurrentPositionAsync({ accuracy: Location.Accuracy.High });
      for (const id of ids) {
        await sendCourierPosition(id, {
          latitude: position.coords.latitude,
          longitude: position.coords.longitude,
          code: null,
          justification: null,
          cylinder: null,
          documentOk: null,
        }).catch(() => undefined);
      }
    };
    void tick();
    const timer = setInterval(() => void tick(), 10_000);
    return () => {
      stopped = true;
      clearInterval(timer);
    };
  }, [key]);
}

/** Abre o app de mapas do aparelho com a rota até o cliente (SPEC-DLV-001 §7). */
function mapsUrl(lat: number, lng: number): string {
  if (Platform.OS === 'ios') return `maps:?daddr=${lat},${lng}`;
  if (Platform.OS === 'android') return `geo:${lat},${lng}?q=${lat},${lng}`;
  return `https://www.openstreetmap.org/directions?to=${lat},${lng}`;
}

/** Foto de prova pela câmera (no navegador de desenvolvimento, o seletor de arquivo). */
async function takeProofPhoto(deliveryId: string): Promise<boolean> {
  const permission = Platform.OS === 'web' ? { granted: true } : await ImagePicker.requestCameraPermissionsAsync();
  if (!permission.granted) return false;
  const picked =
    Platform.OS === 'web'
      ? await ImagePicker.launchImageLibraryAsync({ mediaTypes: ['images'], quality: 0.7 })
      : await ImagePicker.launchCameraAsync({ mediaTypes: ['images'], quality: 0.7 });
  const asset = picked.canceled ? undefined : picked.assets[0];
  if (!asset) return false;
  const type = asset.mimeType ?? 'image/jpeg';
  // React Native envia o arquivo por { uri, name, type }; na web, um Blob de verdade.
  const file =
    Platform.OS === 'web'
      ? await (await fetch(asset.uri)).blob()
      : ({ uri: asset.uri, name: asset.fileName ?? 'entrega.jpg', type } as unknown as Blob);
  await uploadDeliveryProofPhoto(deliveryId, { file });
  return true;
}

const emptyBody = {
  latitude: null,
  longitude: null,
  code: null,
  justification: null,
  cylinder: null,
  documentOk: null,
};

function DeliveryCard({ delivery: d }: { delivery: CourierDeliveryDto }) {
  const queryClient = useQueryClient();
  const [code, setCode] = useState('');
  const [justification, setJustification] = useState('');
  const [error, setError] = useState<string>();

  async function run(action: () => Promise<unknown>) {
    setError(undefined);
    try {
      await action();
    } catch (e) {
      setError(message(e));
    } finally {
      await queryClient.invalidateQueries({ queryKey: getListMyDeliveriesQueryKey() });
    }
  }

  const collect = d.paymentMethod === 'cash_on_delivery' || d.paymentMethod === 'card_on_delivery';
  return (
    <Card accent={d.status === 'on_the_way' ? colors.vertical.delivery : undefined}>
      <Body>{`${t('orders.number', { number: d.orderNumber })} · ${d.customerName ?? ''}`}</Body>
      <Body muted>{`${d.address}${d.addressReference ? ` (${d.addressReference})` : ''}`}</Body>
      {d.customerPhone ? <Body muted>{formatPhone(d.customerPhone)}</Body> : null}
      {d.status === 'on_the_way' ? (
        <View style={{ flexDirection: 'row', gap: 8 }}>
          <Button
            label={t('courierApp.navigate')}
            onPress={() => void Linking.openURL(mapsUrl(d.latitude, d.longitude))}
            testID={`navigate-${d.orderNumber}`}
          />
          {d.customerPhone ? (
            <Button
              label={t('courierApp.call')}
              onPress={() => void Linking.openURL(`tel:+${d.customerPhone!.replace(/\D/g, '')}`)}
            />
          ) : null}
        </View>
      ) : null}
      {d.lines.map((l) => (
        <Body key={l.lineId} muted>{`${l.quantity}× ${l.name}${l.removed ? ` (${t('orders.removed')})` : ''}`}</Body>
      ))}
      {collect ? (
        <Body>
          {t('courierApp.collect', {
            value: formatCents(d.totalCents),
            method: t(k(`orders.method.${d.paymentMethod}`)),
          })}
        </Body>
      ) : null}

      {d.status === 'assigned' ? (
        <Button
          label={t('courierApp.start')}
          onPress={() => run(() => startDelivery(d.id, emptyBody))}
          testID={`start-${d.orderNumber}`}
        />
      ) : null}

      {d.status === 'on_the_way' ? (
        <View style={{ gap: 8 }}>
          {d.requiresCylinder ? (
            <View style={{ gap: 6 }}>
              <Body>{`${t('courierApp.cylinder')}${d.cylinder ? ' ✓' : ''}`}</Body>
              <Button
                label={`${d.cylinder === 'received' ? '✓ ' : ''}${t('courierApp.cylinderReceived')}`}
                onPress={() => run(() => confirmCylinder(d.id, { ...emptyBody, cylinder: 'received' }))}
              />
              <Button
                label={`${d.cylinder === 'sold' ? '✓ ' : ''}${t('courierApp.cylinderSold')}`}
                onPress={() => run(() => confirmCylinder(d.id, { ...emptyBody, cylinder: 'sold' }))}
              />
            </View>
          ) : null}
          {d.requiresAgeCheck ? (
            <View style={{ gap: 6 }}>
              <Body>{`${t('courierApp.ageCheck')}${d.documentOk != null ? ' ✓' : ''}`}</Body>
              <Button
                label={`${d.documentOk === true ? '✓ ' : ''}${t('courierApp.documentOk')}`}
                onPress={() => run(() => checkCustomerDocument(d.id, { ...emptyBody, documentOk: true }))}
              />
              <Button
                label={`${d.documentOk === false ? '✓ ' : ''}${t('courierApp.documentMissing')}`}
                onPress={() => run(() => checkCustomerDocument(d.id, { ...emptyBody, documentOk: false }))}
              />
            </View>
          ) : null}
          {d.requiresCode && !d.codeLocked ? (
            <>
              <Field
                label={t('courierApp.code')}
                value={code}
                onChangeText={(v) => setCode(v.replace(/\D/g, '').slice(0, 4))}
                keyboardType="number-pad"
                testID="delivery-code"
              />
              <Body muted>{t('courierApp.attemptsLeft', { count: d.codeAttemptsLeft })}</Body>
              <Button
                label={t('courierApp.confirm')}
                onPress={() => run(() => confirmDelivery(d.id, { ...emptyBody, code }))}
                disabled={code.length !== 4}
                testID="confirm-delivery"
              />
            </>
          ) : null}
          {d.requiresCode && d.codeLocked ? (
            <>
              <Body>{t('courierApp.locked')}</Body>
              {d.hasProofPhoto ? <Body>{t('courierApp.photoSaved')}</Body> : null}
              <Button
                label={d.hasProofPhoto ? t('courierApp.retakePhoto') : t('courierApp.takePhoto')}
                onPress={() => run(() => takeProofPhoto(d.id))}
                testID="proof-photo"
              />
              <Field
                label={t('courierApp.justification')}
                value={justification}
                onChangeText={setJustification}
                testID="justification"
              />
              <Button
                label={t('courierApp.finishWithout')}
                onPress={() => run(() => confirmDelivery(d.id, { ...emptyBody, justification }))}
                disabled={!justification.trim() || !d.hasProofPhoto}
                testID="finish-without-code"
              />
            </>
          ) : null}
          {!d.requiresCode ? (
            <Button
              label={t('courierApp.confirm')}
              onPress={() => run(() => confirmDelivery(d.id, emptyBody))}
              testID="confirm-delivery"
            />
          ) : null}
        </View>
      ) : null}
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
      setError(message(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Screen>
      <Title>{t('app.courier')}</Title>
      {step === 'phone' ? (
        <>
          <Field
            label={t('auth.phone')}
            value={phone}
            onChangeText={setPhone}
            keyboardType="phone-pad"
            autoComplete="tel"
            testID="phone"
          />
          <Button
            label={t('auth.sendCode')}
            onPress={() => void send()}
            disabled={busy || phone.replace(/\D/g, '').length < 10}
            testID="send-code"
          />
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
            testID="code"
          />
          <Button
            label={t('auth.confirm')}
            onPress={() => void confirm()}
            disabled={busy || code.length !== 6}
            testID="confirm"
          />
          <Button label={t('auth.changePhone')} onPress={() => setStep('phone')} />
        </>
      )}
      {error ? <Body>{error}</Body> : null}
    </Screen>
  );
}
