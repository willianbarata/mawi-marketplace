import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { Platform } from 'react-native';
import Constants from 'expo-constants';
import * as SecureStore from 'expo-secure-store';
import { AuthSession, newIdempotencyKey, type TokenStore } from '@mawi-market/api-client';
import { configureRealtime } from '@mawi-market/realtime';
import { clearDevicePushToken, syncDevicePushToken } from './push';

/** No celular, "localhost" é o próprio celular: usa o IP do computador que serve o Metro. */
export const apiUrl =
  process.env.EXPO_PUBLIC_MARKET_API_URL ?? `http://${Constants.expoConfig?.hostUri?.split(':')[0] ?? 'localhost'}:5180`;

const refreshKey = 'mawi.refresh';
const deviceKey = 'mawi.device';

// Token de renovação no armazenamento seguro do aparelho (Keychain/Keystore); na web de desenvolvimento, localStorage.
async function read(key: string): Promise<string | null> {
  return Platform.OS === 'web' ? localStorage.getItem(key) : SecureStore.getItemAsync(key);
}

async function write(key: string, value: string | null): Promise<void> {
  if (Platform.OS === 'web') {
    if (value) localStorage.setItem(key, value);
    else localStorage.removeItem(key);
    return;
  }
  if (value) await SecureStore.setItemAsync(key, value);
  else await SecureStore.deleteItemAsync(key);
}

const store: TokenStore = { load: () => read(refreshKey), save: (value) => write(refreshKey, value) };

type Status = 'loading' | 'signedOut' | 'signedIn';

const AuthContext = createContext<{ status: Status; session: AuthSession; deviceId: string | null } | null>(null);

/** Sessão do App MAWI (SPEC-IDN-001): retomada ao abrir o app. */
export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<Status>('loading');
  const [deviceId, setDeviceId] = useState<string | null>(null);

  useEffect(() => {
    void (async () => {
      let id = await read(deviceKey);
      if (!id) {
        id = newIdempotencyKey();
        await write(deviceKey, id);
      }
      setDeviceId(id);
    })();
  }, []);

  const session = useMemo(
    () =>
      deviceId
        ? new AuthSession({
            app: 'consumer',
            deviceId,
            deviceName: Constants.deviceName ?? undefined,
            platform: Platform.OS,
            store,
            onChange: (signedIn) => setStatus(signedIn ? 'signedIn' : 'signedOut'),
          })
        : null,
    [deviceId],
  );

  useEffect(() => {
    if (!session) return;
    session.attach(apiUrl);
    configureRealtime({ baseUrl: apiUrl, getAccessToken: () => session.getAccessToken() });
    void session.restore().then((ok) => setStatus(ok ? 'signedIn' : 'signedOut'));
  }, [session]);

  useEffect(() => {
    if (status === 'signedIn' && deviceId) {
      void syncDevicePushToken(deviceId);
    }
  }, [status, deviceId]);

  if (!session) return null;
  return <AuthContext.Provider value={{ status, session, deviceId }}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const value = useContext(AuthContext);
  if (!value) throw new Error('useAuth fora do AuthProvider');
  return value;
}

export { clearDevicePushToken };
