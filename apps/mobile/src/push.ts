import { Platform } from 'react-native';
import Constants from 'expo-constants';
import * as Notifications from 'expo-notifications';
import { registerPushToken, removePushToken } from '@mawi-market/api-client/generated';

let handlerConfigured = false;

/** Registra o token Expo Push do aparelho na API (SPEC-RT-001 RN-RT-05/07). No navegador é ignorado com segurança. */
export async function syncDevicePushToken(deviceId: string): Promise<void> {
  if (Platform.OS === 'web') return;
  try {
    if (!handlerConfigured) {
      Notifications.setNotificationHandler({
        handleNotification: async () => ({
          shouldShowBanner: true,
          shouldShowList: true,
          shouldPlaySound: true,
          shouldSetBadge: false,
        }),
      });
      handlerConfigured = true;
    }

    if (Platform.OS === 'android') {
      await Notifications.setNotificationChannelAsync('pedido_novo', {
        name: 'Pedido novo',
        importance: Notifications.AndroidImportance.MAX,
        sound: 'default',
        vibrationPattern: [0, 300, 200, 300],
      });
    }

    const existing = await Notifications.getPermissionsAsync();
    const status = existing.status === 'granted' ? existing.status : (await Notifications.requestPermissionsAsync()).status;
    if (status !== 'granted') return;

    const projectId = Constants.expoConfig?.extra?.eas?.projectId as string | undefined;
    const token = (await Notifications.getExpoPushTokenAsync(projectId ? { projectId } : undefined)).data;
    if (token) {
      await registerPushToken(deviceId, { platform: Platform.OS, token });
    }
  } catch {
    // Emulador sem Play Services/APNs ou build sem projectId: o app segue funcionando por tempo real/polling.
  }
}

export async function clearDevicePushToken(deviceId: string): Promise<void> {
  if (Platform.OS === 'web') return;
  await removePushToken(deviceId).catch(() => undefined);
}
