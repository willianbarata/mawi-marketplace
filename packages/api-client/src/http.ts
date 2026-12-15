/**
 * Cliente HTTP único usado por todo código gerado (proibido fetch manual para a API).
 * - Base URL configurável (API direta no app; BFF do Next quando houver cookie de sessão).
 * - Erros RFC 9457 viram ApiError com código estável e erros por campo.
 * - Idempotency-Key automático em POST/PATCH quando solicitado.
 */

export interface ApiProblem {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  code?: string;
  errors?: Record<string, string[]>;
  traceId?: string;
}

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    public readonly problem: ApiProblem,
  ) {
    super(problem.title ?? `Erro ${status}`);
    this.name = 'ApiError';
  }

  get code(): string | undefined {
    return this.problem.code;
  }

  /** Erros por campo (camelCase), prontos para o setError do React Hook Form. */
  get fieldErrors(): Record<string, string> {
    return Object.fromEntries(Object.entries(this.problem.errors ?? {}).map(([k, v]) => [k, v[0] ?? '']));
  }
}

export interface ClientConfig {
  baseUrl: string;
  /** Retorna o token (app/web) ou undefined quando o BFF injeta via cookie. */
  getAccessToken?: () => string | undefined | Promise<string | undefined>;
  /** Vendedor em nome de quem o usuário age (cabeçalho X-Seller-Id — rotas /seller/*). */
  getSellerId?: () => string | undefined;
  onUnauthorized?: () => void;
}

let config: ClientConfig = { baseUrl: '' };

export function configureApiClient(next: Partial<ClientConfig>): void {
  config = { ...config, ...next };
}

export const newIdempotencyKey = (): string =>
  globalThis.crypto?.randomUUID?.() ??
  'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => {
    const r = (Math.random() * 16) | 0;
    return (c === 'x' ? r : (r & 0x3) | 0x8).toString(16);
  });

/** Mutator do orval: assinatura (url, init) → Promise<T>. */
export async function marketFetch<T>(url: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json');
  // FormData: o navegador define multipart com o boundary.
  if (init.body && !(init.body instanceof FormData) && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json');

  // Rotas de login são públicas: não pedem token (e a renovação não pode esperar por si mesma).
  const token = url.startsWith('/api/v1/auth/') ? undefined : await config.getAccessToken?.();
  if (token) headers.set('Authorization', `Bearer ${token}`);
  const seller = config.getSellerId?.();
  if (seller) headers.set('X-Seller-Id', seller);

  const method = (init.method ?? 'GET').toUpperCase();
  if ((method === 'POST' || method === 'PATCH') && !headers.has('Idempotency-Key')) {
    headers.set('Idempotency-Key', newIdempotencyKey());
  }

  const response = await fetch(`${config.baseUrl}${url}`, { ...init, headers, credentials: 'include' });

  if (response.status === 401) config.onUnauthorized?.();

  // Arquivos (PDF de etiquetas, recibos, exportações): o corpo vem como Blob.
  if (response.ok && isBinary(response.headers.get('Content-Type'))) {
    return { data: await response.blob(), status: response.status, headers: response.headers } as T;
  }

  const text = await response.text();
  const body: unknown = text ? safeJson(text) : undefined;

  if (!response.ok) {
    const problem: ApiProblem =
      body && typeof body === 'object' ? (body as ApiProblem) : { title: `Erro ${response.status}`, status: response.status };
    throw new ApiError(response.status, problem);
  }

  // O orval (httpClient fetch) espera { data, status, headers }.
  return { data: body, status: response.status, headers: response.headers } as T;
}

export function isBinary(contentType: string | null): boolean {
  if (!contentType) return false;
  const type = contentType.split(';')[0]!.trim().toLowerCase();
  return type === 'application/pdf' || type === 'application/octet-stream' || type === 'application/zip' || type === 'text/csv' || type.startsWith('image/');
}

/** Baixa um arquivo (CSV, PDF etc.) com o nome informado. */
export function downloadBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  a.click();
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

/** Abre o arquivo numa nova aba (PDF) ou baixa com o nome dado quando o navegador bloqueia a aba. */
export function openBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const tab = window.open(url, '_blank');
  if (!tab) {
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    a.click();
  }
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

/** Endereço completo de um caminho da API (fotos públicas: "/api/v1/files/public/..."). */
export function apiUrl(path: string): string {
  return `${config.baseUrl}${path}`;
}

function safeJson(text: string): unknown {
  try {
    return JSON.parse(text);
  } catch {
    return text;
  }
}

/** Extrai o corpo de respostas de sucesso (200/201) geradas pelo orval; undefined caso contrário. */
export function okData<R extends { status: number; data: unknown }>(response: R | undefined): Extract<R, { status: 200 | 201 }>['data'] | undefined {
  return response && (response.status === 200 || response.status === 201) ? (response.data as Extract<R, { status: 200 | 201 }>['data']) : undefined;
}
