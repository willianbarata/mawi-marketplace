# 34 — Benefícios e fidelidade

Status: Rascunho v0.1 · 2026-12-14

**Objetivo:** dar ao consumidor motivo para voltar ao MAWI, e que o benefício **volte para o comércio local**.

## 1. Programas
| Programa | Como funciona | Quem paga |
|---|---|---|
| **Cashback MAWI** | % do pedido vira saldo na carteira, usado em qualquer loja do MAWI | MAWI (campanhas) ou loja (cashback próprio, opcional) |
| **Cupons** | Valor ou % com regras: mínimo, primeira compra, categoria, loja, cidade, horário, limite total e por pessoa | Loja (cupom da loja) ou MAWI (cupom da plataforma) |
| **Clube MAWI+** | Assinatura mensal: frete grátis acima de um mínimo em lojas participantes, cashback em dobro, cupons exclusivos | Consumidor (mensalidade); frete subsidiado por MAWI + lojas participantes |
| **Indique e ganhe** | Quem indica e quem é indicado ganham crédito após a primeira compra do indicado | MAWI |
| **Selos e missões** | Ex.: "3 pedidos no comércio do bairro este mês = R$ 10 de crédito" | MAWI ou parceiros |
| **Recompra** | Água, gás e itens de farmácia de uso contínuo: lembrete e pedido em um toque | — |

## 2. Regras
- RN-BEN-01: Cashback é **saldo não sacável**, com validade (ex.: 90 dias), liberado conforme RN-WAL-01.
- RN-BEN-02: Cupom e cashback não se aplicam a medicamentos (RN-PHA-04) nem a itens de categorias excluídas por regra da cidade.
- RN-BEN-03: Um cupom por loja por pedido + um cupom MAWI por checkout; a ordem de aplicação é: promoção do produto → cupom da loja → cupom MAWI → carteira.
- RN-BEN-04: Indicação vale só para CPF e dispositivo novos; autoindicação é bloqueada (RN-TNS).
- RN-BEN-05: O clube MAWI+ é cancelável a qualquer momento no app, sem multa; o benefício vale até o fim do período pago.
- RN-BEN-06: Loja participante do clube aceita custear parte do frete grátis em troca de destaque para assinantes (acordo registrado no contrato).

## 3. Critérios
- CA-BEN-01: **Dado** um cupom MAWI de R$ 10 e um cupom da loja de 10%, **quando** o subtotal é R$ 100, **então** o total dos itens é R$ 80 e a comissão da loja incide sobre R$ 90 (RN-BIZ-02).
- CA-BEN-02: **Dado** um assinante MAWI+ com pedido acima do mínimo numa loja participante, **então** a taxa de entrega é zero e o custo é lançado entre MAWI e loja conforme o acordo.
- CA-BEN-03: **Dado** uma indicação feita do mesmo dispositivo do indicado, **então** nenhum crédito é gerado e o sinal vai para o antifraude.
