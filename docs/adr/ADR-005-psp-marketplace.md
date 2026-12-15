# ADR-005 — PSP do marketplace

Status: Pendente (F0-PR-05)
Data: 2026-12-14

## Contexto
O marketplace precisa, ao mesmo tempo (03 §3, 20.4):
- **subcontas** para lojas (PJ/MEI), vendedores pessoa física e entregadores, com KYC por API;
- **split** no pagamento entre loja, entregador e plataforma, com o dinheiro nunca passando pela conta do MAWI;
- **custódia** (retenção até a confirmação) para o pagamento protegido do Desapega;
- **estorno parcial** por item, com reversão proporcional do split;
- **pré-autorização e captura** de valor diferente (itens por peso no mercado);
- Pix, cartão tokenizado no app (SDK mobile), e recorrência para o clube MAWI+;
- saque por Pix do entregador para o próprio CPF.

O MAWI Gestão propôs o Asaas no ADR-001 de lá, para um caso mais simples (assinatura do SaaS + subcontas dos tenants). As exigências do marketplace são maiores: custódia, PF em escala, pré-autorização, split de três partes.

## Opções a avaliar
| Opção | Pontos a verificar |
|---|---|
| Asaas | Subcontas PF; custódia; split em três partes; estorno parcial com split; pré-autorização de cartão; SDK mobile de tokenização |
| Pagar.me (Stone) | Recebedores (*recipients*) com split; responsabilidade por chargeback por recebedor; custódia/retenção; pré-autorização |
| Mercado Pago | Split 1:N (exige carteira assessorada); marca forte com o consumidor; custódia |
| Zoop / Iugu (marketplace) | Modelo de marketplace nativo; custódia; preço |
| Efí | Split só entre contas Efí e sem estorno de cobrança com split (desclassifica para delivery, que estorna muito) |

## Critérios de decisão
1. Atende **todos** os requisitos acima por API (eliminatório).
2. Custo efetivo por pedido no mix esperado (Pix vs cartão; ticket médio do delivery).
3. Tempo de KYC da subconta PF (o vendedor do Desapega não pode esperar dias).
4. Qualidade do sandbox e dos webhooks.
5. Prazos de repasse e de liberação da custódia.
6. Possibilidade de usar o **mesmo PSP no MAWI Gestão** (operação e negociação únicas), sem ser eliminatório.

## Decisão
Pendente. Entregável da F0: tabela preenchida com cotações e respostas por escrito dos comerciais, e uma prova de conceito no sandbox do finalista (split em 3 partes + estorno parcial + custódia).
