import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { Platform } from 'react-native';
import Constants from 'expo-constants';
import * as SecureStore from 'expo-secure-store';
import { useQueryClient } from '@tanstack/react-query';
import { AuthSession, newIdempotencyKey, type TokenStore } from '@mawi-market/api-client';
import { configureRealtime } from '@mawi-market/realtime';
import { clearDevicePushToken, syncDevicePushToken } from './push';

/**
 * Endereço da API. No celular, "localhost" é o próprio celular: usamos o IP do computador que serve o Metro
 * (hostUri do Expo). EXPO_PUBLIC_MARKET_API_URL tem prioridade.
 */
export const apiUrl =
  process.env.EXPO_PUBLIC_MARKET_API_URL ?? `http://${Constants.expoConfig?.hostUri?.split(':')[0] ?? 'localhost'}:5180`;

const refreshKey = 'mawi.courier.refresh';
const deviceKey = 'mawi.courier.device';
const sellerKey = 'mawi.courier.seller';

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

interface SessionValue {
  status: Status;
  session: AuthSession;
  /** Loja em que a equipe está trabalhando (vai no cabeçalho X-Seller-Id). */
  sellerId: string | undefined;
  chooseSeller: (id: string | undefined) => void;
  signOut: () => Promise<void>;
}

const SessionContext = createContext<SessionValue | null>(null);

// Lido pelo cliente HTTP a cada chamada.
let activeSellerId: string | undefined;

/** Sessão do MAWI Entregador (SPEC-IDN-001, app "courier"): login por telefone e loja em que entrega. */
export function SessionProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [status, setStatus] = useState<Status>('loading');
  const [deviceId, setDeviceId] = useState<string | null>(null);
  const [sellerId, setSellerId] = useState<string>();

  useEffect(() => {
    void (async () => {
      let id = await read(deviceKey);
      if (!id) {
        id = newIdempotencyKey();
        await write(deviceKey, id);
      }
      activeSellerId = (await read(sellerKey)) ?? undefined;
      setSellerId(activeSellerId);
      setDeviceId(id);
    })();
  }, []);

  const session = useMemo(
    () =>
      deviceId
        ? new AuthSession({
            app: 'courier',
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
    session.attach(apiUrl, { getSellerId: () => activeSellerId });
    configureRealtime({ baseUrl: apiUrl, getAccessToken: () => session.getAccessToken() });
    void session.restore().then((ok) => setStatus(ok ? 'signedIn' : 'signedOut'));
  }, [session]);

  useEffect(() => {
    if (status === 'signedIn' && deviceId) {
      void syncDevicePushToken(deviceId);
    }
  }, [status, deviceId]);

  const chooseSeller = useCallback(
    (id: string | undefined) => {
      activeSellerId = id;
      void write(sellerKey, id ?? null);
      queryClient.removeQueries({ predicate: (q) => String(q.queryKey[0]).startsWith('/api/v1/seller') });
      setSellerId(id);
    },
    [queryClient],
  );

  const signOut = useCallback(async () => {
    if (deviceId) await clearDevicePushToken(deviceId);
    chooseSeller(undefined);
    await session?.signOut();
    queryClient.clear();
  }, [chooseSeller, deviceId, queryClient, session]);

  if (!session) return null;
  return <SessionContext.Provider value={{ status, session, sellerId, chooseSeller, signOut }}>{children}</SessionContext.Provider>;
}

export function useSession(): SessionValue {
  const value = useContext(SessionContext);
  if (!value) throw new Error('useSession fora do SessionProvider');
  return value;
}
