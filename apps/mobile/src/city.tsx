import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react';
import * as Location from 'expo-location';
import { resolveCity, type CityDto as MaybeCity, type ResolvedCityDto } from '@mawi-market/api-client/generated';

export type City = NonNullable<MaybeCity>;

/**
 * Cidade do usuário (SPEC-GEO-001 CA-GEO-03): pela localização do aparelho, com permissão.
 * Sem permissão (ou sem GPS), o usuário escolhe a cidade numa lista.
 */
type CityState =
  | { status: 'locating' }
  | { status: 'served'; city: City }
  /** Fora de cidade atendida; <c>city</c> é a cidade em pré-lançamento/pausada, se houver. */
  | { status: 'notServed'; city: City | null }
  | { status: 'unknown' };

type CityContextValue = CityState & { locate: () => Promise<void>; choose: (city: City) => void };

const CityContext = createContext<CityContextValue | null>(null);

export function CityProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<CityState>({ status: 'locating' });

  const locate = useCallback(async () => {
    setState({ status: 'locating' });
    try {
      const permission = await Location.requestForegroundPermissionsAsync();
      if (!permission.granted) {
        setState({ status: 'unknown' });
        return;
      }

      const position = await Location.getCurrentPositionAsync({ accuracy: Location.Accuracy.Balanced });
      const response = await resolveCity({ lat: position.coords.latitude, lng: position.coords.longitude });
      const resolved = response.data as ResolvedCityDto;
      setState(resolved.served && resolved.city ? { status: 'served', city: resolved.city } : { status: 'notServed', city: resolved.city ?? null });
    } catch {
      setState({ status: 'unknown' });
    }
  }, []);

  useEffect(() => {
    void locate();
  }, [locate]);

  const choose = useCallback((city: City) => setState({ status: 'served', city }), []);

  return <CityContext.Provider value={{ ...state, locate, choose }}>{children}</CityContext.Provider>;
}

export function useCity(): CityContextValue {
  const value = useContext(CityContext);
  if (!value) throw new Error('useCity fora do CityProvider');
  return value;
}
