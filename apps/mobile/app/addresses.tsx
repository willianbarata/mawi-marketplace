import { useState } from 'react';
import { ScrollView, Text, View } from 'react-native';
import * as Location from 'expo-location';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  deleteMyAddress,
  getListMyAddressesQueryKey,
  listMyAddresses,
  lookupCep,
  saveMyAddress,
  type CepResult,
  type SavedAddressDto,
} from '@mawi-market/api-client/generated';
import { t } from '@mawi-market/i18n';
import { colors, spacing } from '@mawi-market/tokens';
import { Body, Button, Card, Field, Screen, Title } from '@mawi-market/ui-native';

type Pin = { latitude: number; longitude: number };
const empty = { label: '', zipCode: '', street: '', number: '', complement: '', reference: '', district: '', city: '', state: '' };

/**
 * Endereços salvos (SPEC-GEO-001 §5.1). CEP preenche rua e bairro; o ponto vem do CEP ou da localização do aparelho.
 * Pino a mais de 300 m do endereço pede confirmação (RN-GEO-04). O mapa para arrastar o pino no app fica para depois (SPEC v1.1).
 */
export default function Addresses() {
  const queryClient = useQueryClient();
  const addresses = useQuery({ queryKey: getListMyAddressesQueryKey(), queryFn: async () => (await listMyAddresses()).data as SavedAddressDto[] });
  const [form, setForm] = useState(empty);
  const [pin, setPin] = useState<Pin>();
  const [error, setError] = useState<string>();
  const [far, setFar] = useState(false);
  const [busy, setBusy] = useState(false);
  const set = (field: keyof typeof empty) => (value: string) => setForm((f) => ({ ...f, [field]: value }));

  async function fromCep() {
    setError(undefined);
    try {
      const found = (await lookupCep(form.zipCode.replace(/\D/g, ''))).data as CepResult;
      setForm((f) => ({ ...f, street: found.street, district: found.district, city: found.city, state: found.state }));
      if (found.latitude != null && found.longitude != null) setPin({ latitude: found.latitude, longitude: found.longitude });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    }
  }

  async function fromDevice() {
    setError(undefined);
    const permission = await Location.requestForegroundPermissionsAsync();
    if (!permission.granted) {
      setError(t('geo.notServed.locationDenied'));
      return;
    }
    const position = await Location.getCurrentPositionAsync({ accuracy: Location.Accuracy.High });
    setPin({ latitude: Math.round(position.coords.latitude * 1e6) / 1e6, longitude: Math.round(position.coords.longitude * 1e6) / 1e6 });
  }

  async function save(confirmFarPin: boolean) {
    setBusy(true);
    setError(undefined);
    try {
      await saveMyAddress({
        ...form,
        label: form.label || null,
        complement: form.complement || null,
        reference: form.reference || null,
        latitude: pin?.latitude ?? null,
        longitude: pin?.longitude ?? null,
        confirmFarPin,
      });
      setForm(empty);
      setPin(undefined);
      setFar(false);
      await queryClient.invalidateQueries({ queryKey: getListMyAddressesQueryKey() });
    } catch (e) {
      setFar(e instanceof ApiError && e.code === 'geo.pin_far');
      setError(e instanceof ApiError ? e.message : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  async function remove(id: string) {
    await deleteMyAddress(id);
    await queryClient.invalidateQueries({ queryKey: getListMyAddressesQueryKey() });
  }

  return (
    <ScrollView>
      <Screen>
        <Title>{t('geo.addresses.title')}</Title>
        {addresses.data?.length === 0 ? <Body muted>{t('geo.addresses.empty')}</Body> : null}
        {addresses.data?.map((a) => (
          <Card key={a.id} accent={colors.vertical.delivery}>
            {a.label ? <Body>{a.label}</Body> : null}
            <Body muted>{`${a.street}, ${a.number}${a.complement ? ` - ${a.complement}` : ''} · ${a.district} · ${a.city}/${a.state}`}</Body>
            <Button label={t('geo.addresses.remove')} onPress={() => void remove(a.id)} />
          </Card>
        ))}
        <Title>{t('geo.addresses.add')}</Title>
        <View style={{ flexDirection: 'row', gap: spacing.sm, alignItems: 'flex-end' }}>
          <Field label={t('geo.addresses.cep')} value={form.zipCode} onChangeText={set('zipCode')} keyboardType="number-pad" maxLength={9} testID="address-cep" />
          <Button label={t('geo.addresses.searchCep')} onPress={() => void fromCep()} testID="address-cep-search" />
        </View>
        <Field label={t('geo.addresses.street')} value={form.street} onChangeText={set('street')} />
        <View style={{ flexDirection: 'row', gap: spacing.sm }}>
          <Field label={t('geo.addresses.number')} value={form.number} onChangeText={set('number')} testID="address-number" />
          <Field label={t('geo.addresses.complement')} value={form.complement} onChangeText={set('complement')} />
        </View>
        <Field label={t('geo.addresses.district')} value={form.district} onChangeText={set('district')} />
        <View style={{ flexDirection: 'row', gap: spacing.sm }}>
          <Field label={t('geo.addresses.city')} value={form.city} onChangeText={set('city')} />
          <Field label={t('geo.addresses.state')} value={form.state} onChangeText={set('state')} maxLength={2} autoCapitalize="characters" />
        </View>
        <Field label={t('geo.addresses.reference')} value={form.reference} onChangeText={set('reference')} />
        <Field label={t('geo.addresses.label')} value={form.label} onChangeText={set('label')} />
        <Body muted>{pin ? `${t('geo.addresses.confirmPin')} (${pin.latitude}, ${pin.longitude})` : t('geo.addresses.pinMissing')}</Body>
        <Button label={t('geo.addresses.useLocation')} onPress={() => void fromDevice()} />
        {error ? <Text style={{ color: colors.danger }}>{error}</Text> : null}
        <Button label={t('geo.addresses.save')} onPress={() => void save(false)} disabled={busy} testID="address-save" />
        {far ? <Button label={t('geo.addresses.saveAnyway')} onPress={() => void save(true)} disabled={busy} /> : null}
      </Screen>
    </ScrollView>
  );
}
