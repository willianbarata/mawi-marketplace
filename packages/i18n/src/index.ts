import { ptBR, type Messages } from './pt-BR';

export { ptBR };
export type { Messages };

type Leaves<T, P extends string = ''> = {
  [K in keyof T & string]: T[K] extends string ? `${P}${K}` : Leaves<T[K], `${P}${K}.`>;
}[keyof T & string];

export type MessageKey = Leaves<Messages>;

/** Tradução por chave ("home.headline"). Chave inexistente devolve a própria chave (aparece no teste visual). */
export function t(key: MessageKey, params?: Record<string, string | number>, messages: Messages = ptBR): string {
  const value = key.split('.').reduce<unknown>((node, part) => (node as Record<string, unknown> | undefined)?.[part], messages);
  if (typeof value !== 'string') return key;
  return params ? value.replace(/\{(\w+)\}/g, (match, name: string) => (name in params ? String(params[name]) : match)) : value;
}
