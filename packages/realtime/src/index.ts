import { useEffect, useRef, useState } from 'react';
import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr';
import { useQueryClient, type QueryKey } from '@tanstack/react-query';

export type RealtimeGroup =
  | { kind: 'seller'; id: string }
  | { kind: 'order'; id: string }
  | { kind: 'chat'; id: string }
  | { kind: 'courier' };

export type RealtimeState = 'connecting' | 'connected' | 'disconnected';

export type RealtimeEventName =
  | 'order.placed'
  | 'order.status_changed'
  | 'order.substitution_proposed'
  | 'delivery.position'
  | 'delivery.courier_assigned'
  | 'delivery.status_changed'
  | 'chat.message_received'
  | 'chat.offer_updated'
  | 'courier.offer_received'
  | 'courier.offer_expired'
  | 'dispatch.no_courier_found';

export const REALTIME_EVENTS: readonly RealtimeEventName[] = [
  'order.placed',
  'order.status_changed',
  'order.substitution_proposed',
  'delivery.position',
  'delivery.courier_assigned',
  'delivery.status_changed',
  'chat.message_received',
  'chat.offer_updated',
  'courier.offer_received',
  'courier.offer_expired',
  'dispatch.no_courier_found',
];

/** Intervalo de polling de reserva quando a conexão em tempo real está ativa (SPEC-RT-001 RN-RT-03). */
export const CONNECTED_BACKUP_POLL_MS = 60_000;

export interface RealtimeConfig {
  baseUrl: string;
  getAccessToken: () => string | undefined | Promise<string | undefined>;
}

let config: RealtimeConfig = {
  baseUrl: '',
  getAccessToken: () => undefined,
};

export function configureRealtime(next: Partial<RealtimeConfig>): void {
  config = { ...config, ...next };
}

export function getRealtimeConfig(): RealtimeConfig {
  return config;
}

/** RN-RT-03: com hub conectado, o polling cai para 60 s; fora do ar, volta ao intervalo de reserva. */
export function resolvePollingInterval(connected: boolean, fallbackMs: number): number {
  return connected ? CONNECTED_BACKUP_POLL_MS : fallbackMs;
}

export interface UseRealtimeOptions {
  group: RealtimeGroup | null | undefined;
  enabled?: boolean;
  invalidate?: readonly QueryKey[];
  onEvent?: (event: RealtimeEventName, payload: unknown) => void;
}

export interface UseRealtimeResult {
  state: RealtimeState;
  connected: boolean;
  pollInterval: (fallbackMs: number) => number;
}

async function joinGroup(connection: HubConnection, group: RealtimeGroup): Promise<void> {
  if (group.kind === 'seller') {
    await connection.invoke('JoinSeller', group.id);
  } else if (group.kind === 'order') {
    await connection.invoke('JoinOrder', group.id);
  } else if (group.kind === 'chat') {
    await connection.invoke('JoinChat', group.id);
  }
  // group.kind === 'courier' já entra automaticamente em OnConnectedAsync pelo token.
}

/**
 * Assina eventos em tempo real do hub `/hubs/market` (SPEC-RT-001).
 * Invalida as consultas informadas do TanStack Query ao receber eventos e cai silenciosamente
 * para polling quando o hub está fora do ar (RN-RT-03, CA-RT-07).
 */
export function useRealtime(options: UseRealtimeOptions): UseRealtimeResult {
  const queryClient = useQueryClient();
  const [state, setState] = useState<RealtimeState>('disconnected');
  const invalidateRef = useRef(options.invalidate);
  const onEventRef = useRef(options.onEvent);

  useEffect(() => {
    invalidateRef.current = options.invalidate;
    onEventRef.current = options.onEvent;
  });

  const groupKind = options.group?.kind;
  const groupId = options.group && 'id' in options.group ? options.group.id : undefined;
  const enabled = (options.enabled ?? true) && !!groupKind;

  useEffect(() => {
    if (!enabled || !groupKind) {
      setState('disconnected');
      return;
    }

    const activeGroup: RealtimeGroup =
      groupKind === 'courier'
        ? { kind: 'courier' }
        : { kind: groupKind, id: groupId! };

    let disposed = false;
    let retryTimer: ReturnType<typeof setTimeout> | undefined;
    const baseUrl = config.baseUrl.replace(/\/$/, '');
    if (!baseUrl) {
      setState('disconnected');
      return;
    }

    const connection = new HubConnectionBuilder()
      .withUrl(`${baseUrl}/hubs/market`, {
        accessTokenFactory: async () => (await config.getAccessToken()) ?? '',
      })
      .withAutomaticReconnect([0, 2_000, 5_000, 10_000, 30_000])
      .configureLogging(LogLevel.None)
      .build();

    const invalidateAll = () => {
      for (const key of invalidateRef.current ?? []) {
        void queryClient.invalidateQueries({ queryKey: key });
      }
    };

    for (const eventName of REALTIME_EVENTS) {
      connection.on(eventName, (payload: unknown) => {
        if (disposed) return;
        onEventRef.current?.(eventName, payload);
        invalidateAll();
      });
    }

    connection.onreconnecting(() => {
      if (!disposed) setState('disconnected');
    });

    connection.onreconnected(async () => {
      if (disposed) return;
      try {
        await joinGroup(connection, activeGroup);
        if (!disposed) {
          setState('connected');
          invalidateAll();
        }
      } catch {
        if (!disposed) setState('disconnected');
      }
    });

    connection.onclose(() => {
      if (!disposed) setState('disconnected');
    });

    const start = async () => {
      if (disposed) return;
      setState('connecting');
      try {
        const token = await config.getAccessToken();
        if (!token || disposed) {
          setState('disconnected');
          return;
        }
        await connection.start();
        if (disposed) return;
        await joinGroup(connection, activeGroup);
        if (!disposed) {
          setState('connected');
        }
      } catch {
        if (!disposed) {
          setState('disconnected');
          // Tenta reconectar depois sem expor erro (CA-RT-07: plano B por polling segue ativo).
          retryTimer = setTimeout(() => void start(), 10_000);
        }
      }
    };

    void start();

    return () => {
      disposed = true;
      if (retryTimer) clearTimeout(retryTimer);
      if (connection.state !== HubConnectionState.Disconnected) {
        void connection.stop().catch(() => undefined);
      }
    };
  }, [enabled, groupKind, groupId, queryClient]);

  const connected = state === 'connected';
  return {
    state,
    connected,
    pollInterval: (fallbackMs: number) => resolvePollingInterval(connected, fallbackMs),
  };
}
