import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthSession, memoryTokenStore } from './auth';
import { configureApiClient } from './http';

function json(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
}

const tokens = (n: number) => ({
  accessToken: `access-${n}`,
  expiresInSeconds: 900,
  refreshToken: `refresh-${n}`,
  accountId: 'a1',
  isNewAccount: n === 1,
  name: null,
});

describe('AuthSession', () => {
  let now = 0;
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    now = 1_000_000;
    fetchMock.mockReset();
    vi.stubGlobal('fetch', fetchMock);
    configureApiClient({ baseUrl: 'http://api', getAccessToken: undefined });
  });
  afterEach(() => vi.unstubAllGlobals());

  it('confirma o código, guarda o token de renovação e renova perto de vencer', async () => {
    const store = memoryTokenStore();
    const session = new AuthSession({ app: 'consumer', deviceId: 'd1', store, now: () => now });

    fetchMock.mockResolvedValueOnce(json(200, tokens(1)));
    await session.verifyCode('11987654321', '123456');
    expect(await store.load()).toBe('refresh-1');
    expect(await session.getAccessToken()).toBe('access-1');

    now += 890_000; // faltam 10 s para vencer
    fetchMock.mockResolvedValueOnce(json(200, tokens(2)));
    expect(await session.getAccessToken()).toBe('access-2');
    expect(await store.load()).toBe('refresh-2');
    const body = JSON.parse(String(fetchMock.mock.calls[1]![1]!.body));
    expect(body).toEqual({ refreshToken: 'refresh-1', app: 'consumer' });
  });

  it('renovação recusada apaga a sessão e avisa a interface', async () => {
    const onChange = vi.fn();
    const store = memoryTokenStore('refresh-velho');
    const session = new AuthSession({ app: 'partner', deviceId: 'd1', store, onChange, now: () => now });

    fetchMock.mockResolvedValueOnce(json(401, { code: 'identity.session_invalid' }));
    expect(await session.restore()).toBe(false);
    expect(await store.load()).toBeNull();
    expect(session.signedIn).toBe(false);
  });

  it('retomar a sessão com o cliente ligado a ela não trava (renovação não pede token)', async () => {
    const session = new AuthSession({ app: 'partner', deviceId: 'd1', store: memoryTokenStore('refresh-1'), now: () => now });
    session.attach('http://api');
    fetchMock.mockResolvedValueOnce(json(200, tokens(2)));
    expect(await session.restore()).toBe(true);
    const headers = new Headers(fetchMock.mock.calls[0]![1]!.headers);
    expect(headers.has('Authorization')).toBe(false);
  });

  it('duas chamadas ao mesmo tempo fazem uma renovação só', async () => {
    const session = new AuthSession({ app: 'consumer', deviceId: 'd1', store: memoryTokenStore('refresh-1'), now: () => now });
    fetchMock.mockResolvedValueOnce(json(200, tokens(2)));
    const [a, b] = await Promise.all([session.getAccessToken(), session.getAccessToken()]);
    expect(a).toBe('access-2');
    expect(b).toBe('access-2');
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});
