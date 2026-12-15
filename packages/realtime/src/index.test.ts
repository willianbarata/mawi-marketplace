import { describe, expect, it } from 'vitest';
import { CONNECTED_BACKUP_POLL_MS, configureRealtime, getRealtimeConfig, resolvePollingInterval } from './index';

describe('realtime', () => {
  it('RN-RT-03: cai para 60 s quando conectado e volta ao fallback quando desconectado', () => {
    expect(resolvePollingInterval(true, 10_000)).toBe(CONNECTED_BACKUP_POLL_MS);
    expect(resolvePollingInterval(true, 5_000)).toBe(60_000);
    expect(resolvePollingInterval(false, 10_000)).toBe(10_000);
    expect(resolvePollingInterval(false, 5_000)).toBe(5_000);
  });

  it('configura baseUrl e provedor de token', () => {
    configureRealtime({ baseUrl: 'http://localhost:5180', getAccessToken: () => 'tok' });
    expect(getRealtimeConfig().baseUrl).toBe('http://localhost:5180');
    expect(getRealtimeConfig().getAccessToken()).toBe('tok');
  });
});
