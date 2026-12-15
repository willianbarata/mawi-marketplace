import { useState } from 'react';
import { Switch, View } from 'react-native';
import { useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@mawi-market/api-client';
import {
  getGetNotificationPreferencesQueryKey,
  updateNotificationPreferences,
  useGetNotificationPreferences,
  type NotificationPreferenceDto,
} from '@mawi-market/api-client/generated';
import { t, type MessageKey } from '@mawi-market/i18n';
import { Body, Card, Screen, Title } from '@mawi-market/ui-native';

const k = (key: string) => key as MessageKey;

/** Preferências de notificações transacionais (SPEC-RT-001 §6.6, RN-RT-04). */
export default function NotificationsScreen() {
  const queryClient = useQueryClient();
  const prefs = useGetNotificationPreferences();
  const items = (prefs.data?.data as NotificationPreferenceDto[] | undefined) ?? [];
  const [feedback, setFeedback] = useState<string>();

  async function toggle(type: string, enabled: boolean) {
    setFeedback(undefined);
    try {
      await updateNotificationPreferences({ preferences: [{ type, enabled }] });
      await queryClient.invalidateQueries({ queryKey: getGetNotificationPreferencesQueryKey() });
      setFeedback(t('notifications.saved'));
    } catch (e) {
      setFeedback(e instanceof ApiError ? e.message : t('common.error'));
    }
  }

  return (
    <Screen>
      <Title>{t('notifications.title')}</Title>
      <Body muted>{t('notifications.help')}</Body>
      {prefs.isLoading ? <Body muted>{t('common.loading')}</Body> : null}
      {prefs.isError ? <Body>{t('common.error')}</Body> : null}
      {items.map((item) => (
        <Card key={item.type}>
          <View style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 12 }}>
            <View style={{ flex: 1 }}>
              <Body>{t(k(`notifications.types.${item.type}`))}</Body>
              {!item.canDisable ? <Body muted>{t('notifications.required')}</Body> : null}
            </View>
            <Switch
              value={item.enabled}
              disabled={!item.canDisable}
              onValueChange={(value) => void toggle(item.type, value)}
              testID={`pref-${item.type}`}
            />
          </View>
        </Card>
      ))}
      {feedback ? <Body muted>{feedback}</Body> : null}
    </Screen>
  );
}
