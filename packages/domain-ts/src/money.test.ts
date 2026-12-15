import { describe, expect, it } from 'vitest';
import { formatCents, formatPhone, parseToCents } from './money';

describe('dinheiro em centavos', () => {
  it('formata centavos em reais', () => {
    expect(formatCents(4990).replace(/\s/g, ' ')).toBe('R$ 49,90');
  });

  it.each([
    ['49,90', 4990],
    ['R$ 1.234,56', 123456],
    ['12', 1200],
    ['0,1', 10],
  ])('converte %s em %d centavos', (input, cents) => {
    expect(parseToCents(input)).toBe(cents);
  });

  it('recusa texto sem número', () => {
    expect(parseToCents('abc')).toBeNull();
  });
});

describe('formatPhone', () => {
  it('formata celular com DDI', () => expect(formatPhone('5511900000014')).toBe('(11) 90000-0014'));
  it('formata fixo sem DDI', () => expect(formatPhone('1133334444')).toBe('(11) 3333-4444'));
  it('mantém formato desconhecido', () => expect(formatPhone('+1 555')).toBe('+1 555'));
});
