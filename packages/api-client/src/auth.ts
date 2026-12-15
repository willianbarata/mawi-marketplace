/**
 * Sessão do login por telefone (SPEC-IDN-001), igual na web e no app: pede o código, confirma, guarda o token de
 * renovação no armazenamento do aparelho e renova o token de acesso antes de vencer (RN-IDN-05).
 */
import { refreshSession, requestOtp, verifyOtp } from './generated/endpoints/auth/auth';
import { logout } from './generated/endpoints/me/me';
import type { AuthTokens } from './generated/model/authTokens';
import type { OtpRequested } from './generated/model/otpRequested';
import { configureApiClient } from './http';

export type ClientApp = 'consumer' | 'partner' | 'courier' | 'backoffice';

/** Onde o token de renovação fica: localStorage na web, armazenamento seguro no app. */
export interface TokenStore {
  load(): Promise<string | null>;
  save(refreshToken: string | null): Promise<void>;
}

export interface AuthSessionOptions {
  app: ClientApp;
  deviceId: string;
  deviceName?: string;
  platform?: string;
  store: TokenStore;
  /** Avisa a interface quando entra ou sai. */
  onChange?: (signedIn: boolean) => void;
  /** Relógio injetável (testes). */
  now?: () => number;
}

const renewMarginMs = 30_000;

export class AuthSession {
  private accessToken: string | null = null;
  private expiresAt = 0;
  private refreshing: Promise<boolean> | null = null;

  constructor(private readonly options: AuthSessionOptions) {}

  get signedIn(): boolean {
    return this.accessToken !== null;
  }

  /** Liga o cliente HTTP a esta sessão (token renovado automaticamente). */
  attach(baseUrl: string, extra: { getSellerId?: () => string | undefined } = {}): void {
    configureApiClient({ baseUrl, getAccessToken: () => this.getAccessToken(), ...extra });
  }

  async requestCode(phone: string): Promise<OtpRequested> {
    const response = await requestOtp({ phone });
    return response.data as OtpRequested;
  }

  async verifyCode(phone: string, code: string): Promise<AuthTokens> {
    const { app, deviceId, deviceName, platform } = this.options;
    const response = await verifyOtp({ phone, code, app, deviceId, deviceName: deviceName ?? null, platform: platform ?? null });
    const tokens = response.data as AuthTokens;
    await this.accept(tokens);
    return tokens;
  }

  /** Retoma a sessão salva (abrir o app de novo). */
  async restore(): Promise<boolean> {
    const saved = await this.options.store.load();
    return saved ? this.refreshWith(saved) : false;
  }

  async getAccessToken(): Promise<string | undefined> {
    if (this.accessToken && this.now() < this.expiresAt - renewMarginMs) return this.accessToken;
    const saved = await this.options.store.load();
    if (!saved) return undefined;
    return (await this.refreshWith(saved)) ? (this.accessToken ?? undefined) : undefined;
  }

  /** Renova agora (ex.: depois de cadastrar loja ou aceitar convite, para o token trazer a loja nova). */
  async renew(): Promise<boolean> {
    const saved = await this.options.store.load();
    return saved ? this.refreshWith(saved) : false;
  }

  async signOut(): Promise<void> {
    try {
      if (this.accessToken) await logout();
    } catch {
      // Sair funciona mesmo sem rede: o token local é apagado de qualquer forma.
    } finally {
      await this.clear();
    }
  }

  private refreshWith(refreshToken: string): Promise<boolean> {
    // Uma renovação por vez: o token de renovação é de uso único.
    this.refreshing ??= (async () => {
      try {
        const response = await refreshSession({ refreshToken, app: this.options.app });
        await this.accept(response.data as AuthTokens);
        return true;
      } catch {
        await this.clear();
        return false;
      } finally {
        this.refreshing = null;
      }
    })();
    return this.refreshing;
  }

  private async accept(tokens: AuthTokens): Promise<void> {
    this.accessToken = tokens.accessToken;
    this.expiresAt = this.now() + tokens.expiresInSeconds * 1000;
    await this.options.store.save(tokens.refreshToken);
    this.options.onChange?.(true);
  }

  private async clear(): Promise<void> {
    const wasSignedIn = this.accessToken !== null;
    this.accessToken = null;
    this.expiresAt = 0;
    await this.options.store.save(null);
    if (wasSignedIn) this.options.onChange?.(false);
  }

  private now(): number {
    return this.options.now?.() ?? Date.now();
  }
}

/** Armazenamento em memória (testes, ou app sem armazenamento seguro). */
export function memoryTokenStore(initial: string | null = null): TokenStore {
  let value = initial;
  return {
    load: async () => value,
    save: async (next) => {
      value = next;
    },
  };
}
