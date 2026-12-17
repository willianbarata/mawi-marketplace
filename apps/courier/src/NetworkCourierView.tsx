import { useEffect, useState } from 'react';
import { Linking, Platform, ScrollView, View } from 'react-native';
import * as Location from 'expo-location';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError, newIdempotencyKey } from '@mawi-market/api-client';
import {
  acceptNetworkOffer,
  completeNetworkDelivery,
  completeNetworkDeliveryWithSupport,
  declineNetworkOffer,
  getGetActiveNetworkDeliveryQueryKey,
  getGetCurrentNetworkOfferQueryKey,
  getGetMyCourierProfileQueryKey,
  getGetMyCourierWalletQueryKey,
  getListMyCourierWithdrawalsQueryKey,
  getListNetworkDeliveryHistoryQueryKey,
  pickupNetworkDelivery,
  requestCourierWithdrawal,
  setCourierAvailability,
  submitCourierProfile,
  trackNetworkDeliveryPosition,
  uploadCourierDocument,
  uploadNetworkProofPhoto,
  upsertMyCourierProfile,
  useGetActiveNetworkDelivery,
  useGetCurrentNetworkOffer,
  useGetMyCourierProfile,
  useGetMyCourierWallet,
  useListMyCourierWithdrawals,
  useListNetworkDeliveryHistory,
  type ActiveNetworkDeliveryDto,
  type CourierPayoutDto,
  type CourierProfileDto,
  type CourierWalletDto,
  type NetworkDeliveryHistoryItemDto,
  type NetworkOfferDto,
} from '@mawi-market/api-client/generated';
import { formatCents, parseToCents } from '@mawi-market/domain-ts';
import { t, type MessageKey } from '@mawi-market/i18n';
import { useRealtime } from '@mawi-market/realtime';
import { colors } from '@mawi-market/tokens';
import { Body, Button, Card, Field, Row, Title } from '@mawi-market/ui-native';

const k = (key: string) => key as MessageKey;
const errText = (e: unknown) => (e instanceof ApiError ? e.message : t('common.error'));

// PNG 2x2 mínimo para upload de demonstração no navegador (E2E e desenvolvimento local).
const DEMO_PNG_BASE64 =
  'iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==';

function makeDemoPngBlob(): Blob {
  const binary = atob(DEMO_PNG_BASE64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
  return new Blob([bytes], { type: 'image/png' });
}

function mapsUrl(lat: number, lng: number): string {
  if (Platform.OS === 'ios') return `maps:?daddr=${lat},${lng}`;
  if (Platform.OS === 'android') return `geo:${lat},${lng}?q=${lat},${lng}`;
  return `https://www.openstreetmap.org/directions?to=${lat},${lng}`;
}

/** Aba Rede MAWI: ficar online, receber/aceitar/recusar ofertas em tempo real, coleta, GPS e entrega segura (SPEC-LOG-002 / F5-APP-01). */
export function NetworkTab() {
  const queryClient = useQueryClient();
  const rt = useRealtime({
    group: { kind: 'courier' },
    invalidate: [
      getGetCurrentNetworkOfferQueryKey(),
      getGetActiveNetworkDeliveryQueryKey(),
      getGetMyCourierWalletQueryKey(),
      getListNetworkDeliveryHistoryQueryKey(),
    ],
  });

  const profileQuery = useGetMyCourierProfile({ query: { retry: false } });
  const profile = profileQuery.data?.status === 200 ? (profileQuery.data.data as CourierProfileDto) : undefined;
  const isApproved = profile?.status === 'approved';
  const isOnline = Boolean(profile?.isOnline);

  const offerQuery = useGetCurrentNetworkOffer({
    query: {
      enabled: isApproved,
      retry: false,
      refetchInterval: rt.pollInterval(4_000),
    },
  });
  const activeQuery = useGetActiveNetworkDelivery({
    query: {
      enabled: isApproved,
      retry: false,
      refetchInterval: rt.pollInterval(5_000),
    },
  });

  const offer = offerQuery.data?.status === 200 ? (offerQuery.data.data as NetworkOfferDto) : undefined;
  const active = activeQuery.data?.status === 200 ? (activeQuery.data.data as ActiveNetworkDeliveryDto) : undefined;

  const [pickupCode, setPickupCode] = useState('');
  const [deliveryCode, setDeliveryCode] = useState('');
  const [supportNote, setSupportNote] = useState('');
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [secondsLeft, setSecondsLeft] = useState<number>(30);

  // Contagem regressiva da oferta de 30s
  useEffect(() => {
    if (!offer) return;
    const update = () => {
      const diff = Math.max(0, Math.ceil((new Date(offer.expiresAt).getTime() - Date.now()) / 1000));
      setSecondsLeft(diff);
    };
    update();
    const timer = setInterval(update, 1000);
    return () => clearInterval(timer);
  }, [offer]);

  // GPS automático a cada 10s apenas enquanto entrega da Rede MAWI estiver on_the_way (RN-LOG-04)
  useEffect(() => {
    if (!active || active.status !== 'on_the_way' || Platform.OS === 'web') return;
    let cancelled = false;
    const tick = async () => {
      try {
        const perm = await Location.requestForegroundPermissionsAsync();
        if (!perm.granted || cancelled) return;
        const pos = await Location.getCurrentPositionAsync({ accuracy: Location.Accuracy.High });
        await trackNetworkDeliveryPosition(active.deliveryId, {
          latitude: pos.coords.latitude,
          longitude: pos.coords.longitude,
        });
      } catch {
        // segue no próximo ciclo
      }
    };
    void tick();
    const timer = setInterval(() => void tick(), 10_000);
    return () => {
      cancelled = true;
      clearInterval(timer);
    };
  }, [active]);

  const invalidateAll = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: getGetMyCourierProfileQueryKey() }),
      queryClient.invalidateQueries({ queryKey: getGetCurrentNetworkOfferQueryKey() }),
      queryClient.invalidateQueries({ queryKey: getGetActiveNetworkDeliveryQueryKey() }),
      queryClient.invalidateQueries({ queryKey: getListNetworkDeliveryHistoryQueryKey() }),
      queryClient.invalidateQueries({ queryKey: getGetMyCourierWalletQueryKey() }),
    ]);
  };

  const run = async (fn: () => Promise<unknown>, okMsg?: string) => {
    setError(null);
    setNotice(null);
    try {
      await fn();
      if (okMsg) setNotice(okMsg);
      await invalidateAll();
    } catch (e) {
      setError(errText(e));
    }
  };

  return (
    <ScrollView contentContainerStyle={{ gap: 12, paddingBottom: 24 }}>
      <Title>{t('courierNet.network.title')}</Title>
      <Body muted>{t('courierNet.network.rulesHint')}</Body>

      {error ? <Body testID="network-error">{error}</Body> : null}
      {notice ? <Body testID="network-notice">{notice}</Body> : null}

      {!isApproved ? (
        <Card accent={colors.warning}>
          <Body>{t('courierNet.network.mustBeApproved')}</Body>
        </Card>
      ) : (
        <Card accent={isOnline ? colors.success : colors.surface.border}>
          <Body testID="online-status">
            {isOnline ? t('courierNet.network.statusOnline') : t('courierNet.network.statusOffline')}
          </Body>
          <Button
            label={isOnline ? t('courierNet.network.goOffline') : t('courierNet.network.goOnline')}
            variant={isOnline ? 'outline' : 'primary'}
            testID="toggle-online-btn"
            onPress={() =>
              void run(() =>
                setCourierAvailability({
                  isOnline: !isOnline,
                  latitude: -22.321,
                  longitude: -49.072,
                }),
              )
            }
          />
        </Card>
      )}

      {offer && !active ? (
        <Card accent={colors.accent.main} testID="network-offer-card">
          <Title>{t('courierNet.network.offerTitle')}</Title>
          <Body>{t('courierNet.network.offerPickup', { store: offer.pickupStoreName, address: offer.pickupAddress })}</Body>
          <Body testID="offer-district">{t('courierNet.network.offerDistrict', { district: offer.destinationDistrict })}</Body>
          <Body muted>{t('courierNet.network.offerDistance', { km: offer.estimatedDistanceKm.toFixed(1) })}</Body>
          <Body testID="offer-payout">{t('courierNet.network.offerPayout', { amount: formatCents(offer.courierPayoutCents) })}</Body>
          <Body muted>{t('courierNet.network.offerExpires', { seconds: secondsLeft })}</Body>
          <View style={{ flexDirection: 'row', gap: 8 }}>
            <View style={{ flex: 1 }}>
              <Button
                label={t('courierNet.network.acceptOffer')}
                testID="accept-offer-btn"
                onPress={() => void run(() => acceptNetworkOffer(offer.offerId))}
              />
            </View>
            <View style={{ flex: 1 }}>
              <Button
                label={t('courierNet.network.declineOffer')}
                variant="outline"
                testID="decline-offer-btn"
                onPress={() => void run(() => declineNetworkOffer(offer.offerId))}
              />
            </View>
          </View>
        </Card>
      ) : null}

      {active ? (
        <Card accent={colors.brand.main} testID="active-delivery-card">
          <Title>{t('courierNet.network.activeTitle')}</Title>
          <Body>{`${t('orders.number', { number: active.orderNumber })} · ${formatCents(active.courierPayoutCents)}`}</Body>
          <Body muted>{t('courierNet.network.offerPickup', { store: active.pickupStoreName, address: active.pickupAddress })}</Body>
          <Body>{active.destinationAddress}</Body>

          {active.status === 'assigned' ? (
            <View style={{ gap: 8 }}>
              <Field
                label={t('courierNet.network.pickupCodeLabel')}
                value={pickupCode}
                onChangeText={setPickupCode}
                testID="pickup-code-input"
              />
              <Button
                label={t('courierNet.network.confirmPickup')}
                testID="confirm-pickup-btn"
                disabled={!pickupCode.trim()}
                onPress={() => void run(() => pickupNetworkDelivery(active.deliveryId, { pickupCode: pickupCode.trim() }))}
              />
            </View>
          ) : null}

          {active.status === 'on_the_way' ? (
            <View style={{ gap: 8 }}>
              <View style={{ flexDirection: 'row', gap: 8 }}>
                <View style={{ flex: 1 }}>
                  <Button
                    label={t('courierApp.navigate')}
                    variant="outline"
                    onPress={() => void Linking.openURL(mapsUrl(active.destinationLatitude, active.destinationLongitude))}
                  />
                </View>
                <View style={{ flex: 1 }}>
                  <Button
                    label={t('courierNet.network.sendGps')}
                    variant="outline"
                    testID="send-gps-btn"
                    onPress={() =>
                      void run(() =>
                        trackNetworkDeliveryPosition(active.deliveryId, {
                          latitude: active.destinationLatitude,
                          longitude: active.destinationLongitude,
                        }),
                      )
                    }
                  />
                </View>
              </View>

              {!active.codeLocked ? (
                <>
                  <Field
                    label={t('courierNet.network.deliveryCodeLabel')}
                    value={deliveryCode}
                    onChangeText={(v) => setDeliveryCode(v.replace(/\D/g, '').slice(0, 4))}
                    keyboardType="number-pad"
                    testID="delivery-code-input"
                  />
                  <Button
                    label={t('courierNet.network.confirmDelivery')}
                    testID="confirm-delivery-btn"
                    disabled={active.requiresCode && deliveryCode.length !== 4}
                    onPress={() =>
                      void run(
                        () => completeNetworkDelivery(active.deliveryId, { code: deliveryCode }),
                        t('courierNet.network.deliveryDone'),
                      )
                    }
                  />
                </>
              ) : (
                <>
                  <Body>{t('courierNet.network.attemptsExceeded')}</Body>
                  <Button
                    label={t('courierNet.network.attachProof')}
                    variant="outline"
                    testID="attach-proof-btn"
                    onPress={() => void run(() => uploadNetworkProofPhoto(active.deliveryId, { file: makeDemoPngBlob() }))}
                  />
                  <Field
                    label={t('courierNet.network.supportNoteLabel')}
                    value={supportNote}
                    onChangeText={setSupportNote}
                    testID="support-note-input"
                  />
                  <Button
                    label={t('courierNet.network.completeWithSupport')}
                    testID="complete-with-support-btn"
                    disabled={!active.hasProofPhoto || supportNote.trim().length < 5}
                    onPress={() =>
                      void run(
                        () => completeNetworkDeliveryWithSupport(active.deliveryId, { supportNote: supportNote.trim() }),
                        t('courierNet.network.deliveryDone'),
                      )
                    }
                  />
                </>
              )}
            </View>
          ) : null}
        </Card>
      ) : null}

      {isApproved && isOnline && !offer && !active ? (
        <Body muted>{t('courierNet.network.noOffers')}</Body>
      ) : null}
    </ScrollView>
  );
}

const vehicleOptions = ['foot', 'bike', 'motorcycle', 'car'] as const;

/** Aba Cadastro: dados do entregador, veículo, documentos privados e envio para revisão (SPEC-LOG-001). */
export function OnboardingTab() {
  const queryClient = useQueryClient();
  const profileQuery = useGetMyCourierProfile({ query: { retry: false } });
  const profile = profileQuery.data?.status === 200 ? (profileQuery.data.data as CourierProfileDto) : undefined;

  const [fullName, setFullName] = useState('');
  const [cpf, setCpf] = useState('');
  const [pixKey, setPixKey] = useState('');
  const [city, setCity] = useState('Cidade Exemplo');
  const [stateUf, setStateUf] = useState('SP');
  const [vehicleType, setVehicleType] = useState<string>('bike');
  const [vehiclePlate, setVehiclePlate] = useState('');
  const [vehicleModel, setVehicleModel] = useState('');
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!profile) return;
    setFullName((prev) => prev || profile.fullName);
    setCity((prev) => prev || profile.city);
    setStateUf((prev) => prev || profile.state);
    setVehicleType(profile.vehicleType);
    if (profile.vehiclePlate) setVehiclePlate((prev) => prev || profile.vehiclePlate || '');
    if (profile.vehicleModel) setVehicleModel((prev) => prev || profile.vehicleModel || '');
  }, [profile]);

  const isMotorized = vehicleType === 'motorcycle' || vehicleType === 'car';

  const run = async (fn: () => Promise<unknown>, okMsg?: string) => {
    setError(null);
    setNotice(null);
    try {
      await fn();
      if (okMsg) setNotice(okMsg);
      await queryClient.invalidateQueries({ queryKey: getGetMyCourierProfileQueryKey() });
    } catch (e) {
      setError(errText(e));
    }
  };

  return (
    <ScrollView contentContainerStyle={{ gap: 12, paddingBottom: 24 }}>
      <Title>{t('courierNet.onboarding.title')}</Title>
      <Body muted>{t('courierNet.onboarding.subtitle')}</Body>

      {profile ? (
        <Card accent={profile.status === 'approved' ? colors.success : colors.info}>
          <Body testID="profile-status">
            {t('courierNet.onboarding.statusBanner', { status: t(k(`couriers.status.${profile.status}`)) })}
          </Body>
          {profile.status === 'suspended_document_expired' ? <Body>{t('courierNet.onboarding.expiredAlert')}</Body> : null}
          {profile.rejectionReason ? <Body muted>{profile.rejectionReason}</Body> : null}
        </Card>
      ) : null}

      {error ? <Body>{error}</Body> : null}
      {notice ? <Body>{notice}</Body> : null}

      <Field label={t('courierNet.onboarding.fullName')} value={fullName} onChangeText={setFullName} testID="courier-fullname" />
      <Field label={t('courierNet.onboarding.cpf')} value={cpf} onChangeText={(v) => setCpf(v.replace(/\D/g, '').slice(0, 11))} keyboardType="number-pad" testID="courier-cpf" />
      <Field label={t('courierNet.onboarding.pixKey')} value={pixKey} onChangeText={(v) => setPixKey(v.replace(/\D/g, '').slice(0, 11))} keyboardType="number-pad" testID="courier-pix" />
      <View style={{ flexDirection: 'row', gap: 8 }}>
        <Field label={t('courierNet.onboarding.city')} value={city} onChangeText={setCity} testID="courier-city" />
        <Field label={t('courierNet.onboarding.state')} value={stateUf} onChangeText={(v) => setStateUf(v.toUpperCase().slice(0, 2))} testID="courier-state" />
      </View>

      <Body muted>{t('courierNet.onboarding.vehicleType')}</Body>
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8 }}>
        {vehicleOptions.map((v) => (
          <Button
            key={v}
            label={t(k(`couriers.vehicle.${v}`))}
            variant={vehicleType === v ? 'primary' : 'outline'}
            testID={`vehicle-${v}`}
            onPress={() => setVehicleType(v)}
          />
        ))}
      </View>

      {isMotorized ? (
        <>
          <Field label={t('courierNet.onboarding.vehiclePlate')} value={vehiclePlate} onChangeText={setVehiclePlate} testID="courier-plate" />
          <Field label={t('courierNet.onboarding.vehicleModel')} value={vehicleModel} onChangeText={setVehicleModel} testID="courier-model" />
        </>
      ) : null}

      <Button
        label={t('courierNet.onboarding.saveProfile')}
        testID="save-profile-btn"
        onPress={() =>
          void run(
            () =>
              upsertMyCourierProfile({
                fullName: fullName.trim(),
                cpf: cpf.trim(),
                pixKey: (pixKey || cpf).trim(),
                city: city.trim(),
                state: stateUf.trim(),
                vehicleType,
                vehiclePlate: isMotorized ? vehiclePlate.trim() : null,
                vehicleModel: isMotorized ? vehicleModel.trim() : null,
              }),
            t('courierNet.onboarding.savedNotice'),
          )
        }
      />

      {profile ? (
        <Card>
          <Title>{t('courierNet.onboarding.docsTitle')}</Title>
          {profile.requiredDocuments.map((kind) => {
            const uploaded = profile.documents.some((d) => d.kind === kind && d.status !== 'rejected' && d.status !== 'expired');
            const needsExpiry = kind === 'cnh' || kind === 'vehicle_doc';
            const futureIso = needsExpiry ? new Date(Date.now() + 365 * 86400_000).toISOString() : undefined;
            return (
              <View key={kind} style={{ gap: 6, marginTop: 6 }}>
                <Body>
                  {`${t(k(`couriers.docKind.${kind}`))} — ${uploaded ? t('courierNet.onboarding.docUploaded') : t('courierNet.onboarding.docMissing')}`}
                </Body>
                <Button
                  label={t('courierNet.onboarding.uploadDoc', { kind: t(k(`couriers.docKind.${kind}`)) })}
                  variant="outline"
                  testID={`upload-doc-${kind}`}
                  onPress={() =>
                    void run(() =>
                      uploadCourierDocument({ file: makeDemoPngBlob() }, { kind, expiresAt: futureIso }),
                    )
                  }
                />
              </View>
            );
          })}

          {['draft', 'rejected', 'suspended_document_expired'].includes(profile.status) ? (
            <View style={{ marginTop: 12 }}>
              <Button
                label={t('courierNet.onboarding.submitReview')}
                testID="submit-profile-btn"
                onPress={() => void run(() => submitCourierProfile(), t('courierNet.onboarding.submittedNotice'))}
              />
            </View>
          ) : null}
        </Card>
      ) : null}
    </ScrollView>
  );
}

/** Aba Histórico anonimizado (RN-LOG-04 / CA-LOG-02): exibe apenas bairro e ganho, nunca endereço completo nem telefone. */
export function HistoryTab() {
  const historyQuery = useListNetworkDeliveryHistory({ limit: 50 }, { query: { retry: false } });
  const items = historyQuery.data?.status === 200 ? (historyQuery.data.data as NetworkDeliveryHistoryItemDto[]) : [];

  return (
    <ScrollView contentContainerStyle={{ gap: 12, paddingBottom: 24 }}>
      <Title>{t('courierNet.history.title')}</Title>
      <Body muted testID="history-privacy-notice">
        {t('courierNet.history.privacyNotice')}
      </Body>
      <View testID="history-list" style={{ gap: 8 }}>
        {items.length === 0 ? (
          <Body muted>{t('courierNet.history.empty')}</Body>
        ) : (
          items.map((item) => (
            <Card key={item.deliveryId} testID="history-item">
              <Body>
                {t('courierNet.history.itemLine', {
                  district: item.destinationDistrict,
                  payout: formatCents(item.courierPayoutCents),
                })}
              </Body>
              <Body muted>
                {`${t('orders.number', { number: item.orderNumber })} · ${item.destinationCity} - ${item.destinationState}${item.deliveredAt ? ` · ${new Date(item.deliveredAt).toLocaleString('pt-BR')}` : ''}`}
              </Body>
            </Card>
          ))
        )}
      </View>
    </ScrollView>
  );
}

/** Aba Carteira: saldo disponível, ganho/hora (docs/03 §6), extrato append-only e saque Pix para o próprio CPF (SPEC-LOG-003). */
export function WalletTab() {
  const queryClient = useQueryClient();
  const walletQuery = useGetMyCourierWallet({ limit: 50 }, { query: { retry: false } });
  const withdrawalsQuery = useListMyCourierWithdrawals({ limit: 20 }, { query: { retry: false } });

  const wallet = walletQuery.data?.status === 200 ? (walletQuery.data.data as CourierWalletDto) : undefined;
  const withdrawals = withdrawalsQuery.data?.status === 200 ? (withdrawalsQuery.data.data as CourierPayoutDto[]) : [];

  const [amountInput, setAmountInput] = useState('');
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const handleWithdraw = async () => {
    setError(null);
    setNotice(null);
    const cents = parseToCents(amountInput);
    if (!cents || cents <= 0) {
      setError(t('common.error'));
      return;
    }

    try {
      await requestCourierWithdrawal({
        amountCents: cents,
        pixKey: null,
        idempotencyKey: newIdempotencyKey(),
      });
      setAmountInput('');
      setNotice(t('courierNet.wallet.withdrawDone'));
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: getGetMyCourierWalletQueryKey() }),
        queryClient.invalidateQueries({ queryKey: getListMyCourierWithdrawalsQueryKey() }),
      ]);
    } catch (e) {
      setError(errText(e));
    }
  };

  return (
    <ScrollView contentContainerStyle={{ gap: 12, paddingBottom: 24 }}>
      <Title>{t('courierNet.wallet.title')}</Title>

      {wallet ? (
        <>
          <Card accent={colors.success}>
            <Body muted>{t('courierNet.wallet.availableBalance')}</Body>
            <View testID="wallet-balance">
              <Title>{formatCents(wallet.availableCents)}</Title>
            </View>
            <Row title={t('courierNet.wallet.earnings30d')} trailing={formatCents(wallet.totalEarned30dCents)} />
            <Row title={t('courierNet.wallet.onlineHours30d')} trailing={`${wallet.onlineHours30d.toFixed(1)} h`} />
            <View testID="wallet-earnings-hour">
              <Row title={t('courierNet.wallet.earningsPerHour')} trailing={formatCents(wallet.averageEarningsPerHourCents)} />
            </View>
          </Card>

          <Card>
            <Title>{t('courierNet.wallet.withdrawTitle')}</Title>
            <Body muted>{t('courierNet.wallet.withdrawHint')}</Body>
            {error ? <Body>{error}</Body> : null}
            {notice ? <Body testID="withdraw-notice">{notice}</Body> : null}
            <Field
              label={t('courierNet.wallet.amountLabel')}
              value={amountInput}
              onChangeText={setAmountInput}
              keyboardType="decimal-pad"
              testID="withdraw-amount-input"
            />
            <Button
              label={t('courierNet.wallet.withdrawBtn')}
              testID="withdraw-btn"
              onPress={() => void handleWithdraw()}
            />
          </Card>

          <Card testID="wallet-withdrawals-list">
            <Title>{t('courierNet.wallet.withdrawalsTitle')}</Title>
            {withdrawals.length === 0 ? (
              <Body muted>{t('couriers.admin.withdrawalsEmpty')}</Body>
            ) : (
              withdrawals.map((w) => (
                <Row
                  key={w.id}
                  title={`${t(k(`courierNet.wallet.payoutStatus.${w.status}`))} · ${new Date(w.createdAt).toLocaleDateString('pt-BR')}`}
                  trailing={formatCents(w.amountCents)}
                />
              ))
            )}
          </Card>

          <Card testID="wallet-ledger-list">
            <Title>{t('courierNet.wallet.ledgerTitle')}</Title>
            {wallet.entries.length === 0 ? (
              <Body muted>{t('courierNet.wallet.ledgerEmpty')}</Body>
            ) : (
              wallet.entries.map((entry) => (
                <Row
                  key={entry.id}
                  title={`${t(k(`courierNet.wallet.entryKind.${entry.kind}`))} · ${entry.description}`}
                  trailing={`${entry.amountCents >= 0 ? '+' : ''}${formatCents(entry.amountCents)}`}
                />
              ))
            )}
          </Card>
        </>
      ) : (
        <Body muted>{t('courierNet.network.mustBeApproved')}</Body>
      )}
    </ScrollView>
  );
}
