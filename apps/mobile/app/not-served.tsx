import { useState } from 'react';
import { Pressable, ScrollView, Text, View } from 'react-native';
import { router } from 'expo-router';
import { useQuery } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import { getListOpenCitiesQueryKey, joinWaitlist, listOpenCities } from '@mawi-market/api-client/generated';
import { t } from '@mawi-market/i18n';
import { colors, spacing, typography } from '@mawi-market/tokens';
import { Body, Button, Card, Field, Row, Screen, Title } from '@mawi-market/ui-native';
import { useCity, type City } from '../src/city';

/** "O MAWI ainda não chegou aqui" (CA-GEO-03): lista de espera com consentimento (RN-GEO-06) ou escolha de cidade aberta. */
export default function NotServed() {
  const city = useCity();
  const pending = city.status === 'notServed' ? city.city : null;
  const cities = useQuery({ queryKey: getListOpenCitiesQueryKey(), queryFn: async () => ((await listOpenCities()).data as (City | null)[]).filter((c): c is City => c !== null) });
  const [contact, setContact] = useState('');
  const [cityName, setCityName] = useState('');
  const [consent, setConsent] = useState(false);
  const [error, setError] = useState<string>();
  const [done, setDone] = useState(false);
  const [busy, setBusy] = useState(false);

  async function notify() {
    setBusy(true);
    setError(undefined);
    try {
      await joinWaitlist({
        cityId: pending?.id ?? null,
        cityName: pending ? pending.name : cityName.trim() || null,
        state: pending?.state ?? null,
        contact,
        consent,
      });
      setDone(true);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.error'));
    } finally {
      setBusy(false);
    }
  }

  return (
    <ScrollView contentContainerStyle={{ flexGrow: 1 }}>
      <Screen>
        <Title>{t('geo.notServed.title')}</Title>
        <Body muted>{pending ? t('geo.notServed.soon', { city: pending.name }) : t('geo.notServed.body')}</Body>
        {done ? (
          <Card accent={colors.success}>
            <Body>{t('geo.notServed.done')}</Body>
          </Card>
        ) : (
          <View style={{ gap: spacing.md }}>
            {!pending ? <Field label={t('geo.notServed.cityName')} value={cityName} onChangeText={setCityName} /> : null}
            <Field label={t('geo.notServed.contact')} value={contact} onChangeText={setContact} autoCapitalize="none" keyboardType="email-address" testID="waitlist-contact" />
            <Pressable
              accessibilityRole="checkbox"
              accessibilityState={{ checked: consent }}
              onPress={() => setConsent(!consent)}
              style={{ flexDirection: 'row', gap: spacing.sm, alignItems: 'center', minHeight: 44 }}
              testID="waitlist-consent"
            >
              <Text style={{ fontSize: typography.size.xl, color: colors.brand.main }}>{consent ? '☑' : '☐'}</Text>
              <Text style={{ flex: 1, color: colors.text.primary, fontSize: typography.size.md }}>{t('geo.notServed.consent')}</Text>
            </Pressable>
            {error ? <Text style={{ color: colors.danger }}>{error}</Text> : null}
            <Button label={t('geo.notServed.notify')} onPress={() => void notify()} disabled={busy || !consent || contact.trim().length < 5} testID="waitlist-notify" />
          </View>
        )}
        {cities.data && cities.data.length > 0 ? (
          <View style={{ gap: spacing.xs }}>
            <Body muted>{t('geo.notServed.pick')}</Body>
            {cities.data.map((c) => (
              <Row
                key={c.id}
                title={`${c.name}/${c.state}`}
                trailing="›"
                onPress={() => {
                  city.choose(c);
                  router.replace('/');
                }}
              />
            ))}
          </View>
        ) : null}
      </Screen>
    </ScrollView>
  );
}
