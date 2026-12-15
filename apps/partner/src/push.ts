import { Platform } from 'react-native';
import Constants from 'expo-constants';
import * as Notifications from 'expo-notifications';
import { registerPushToken, removePushToken } from '@mawi-market/api-client/generated';

let handlerConfigured = false;

/** Registra o token Expo Push do aparelho na API e cria canal de alta prioridade para pedido novo (RN-RT-05/07). */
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
        vibrationPattern: [0, 400, 200, 400],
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
    // Segue funcionando em tempo real/polling sem bloquear o app.
  }
}

export async function clearDevicePushToken(deviceId: string): Promise<void> {
  if (Platform.OS === 'web') return;
  await removePushToken(deviceId).catch(() => undefined);
}
