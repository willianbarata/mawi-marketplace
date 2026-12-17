# SPEC-LOG-003 — Carteira de ganhos do entregador, split e saque por Pix

Status: **Implementada v1.0** (dono do produto, 2026-12-16)
Módulo: `couriers` (carteira + saques) + `delivery` + `audit` + `courier` (app MAWI Entregador — Etapa 27 `F5-APP-01`) · Fase: F5 — Rede MAWI de entregadores (Bloco D — Etapas 26–27, `F5-BE-03` + `F5-APP-01`) · Autor: Antigravity · Data: 2026-12-16
Specs relacionadas: [docs/33-logistica-entregadores.md](../33-logistica-entregadores.md) (`RN-LOG-06`), [docs/03-regulatorio.md](../03-regulatorio.md) (§3, §6), [SPEC-LOG-001](SPEC-LOG-001-cadastro-entregadores.md), [SPEC-LOG-002](SPEC-LOG-002-despacho-rede-mawi.md), [ADR-005](../adr/ADR-005-psp-marketplace.md)

## 1. Contexto e problema
Ao concluir entregas pela Rede MAWI (`SPEC-LOG-002`), o entregador autônomo precisa ver seus ganhos creditados de forma transparente na carteira e poder solicitar **saque via Pix para a conta do próprio CPF (`RN-LOG-06`)**. Como o PSP real depende do fechamento do `ADR-005`, toda a contabilidade append-only e o fluxo de saque usam a porta `ICourierPayoutGateway` com implementação simulada em dev/testes, pronta para plugar o PSP definitivo sem refatoração.

Na sequência imediata (Etapa 27, `F5-APP-01`), o app **MAWI Entregador (`apps/courier`)** reúne todas as telas da F5: cadastro e envio de documentos, alternância Online/Offline, recebimento/aceite/recusa de ofertas em tempo real, coleta/GPS/entrega com código ou foto, histórico sem endereço do cliente e carteira com extrato e saque Pix.

## 2. Histórias de usuário
- **US-LOG3-01 (Crédito automático e extrato de ganhos)**: como **entregador**, quero ver cada corrida concluída creditada automaticamente na minha carteira com saldo disponível, total ganho no mês e média por hora trabalhada (`docs/03 §6`).
- **US-LOG3-02 (Saque por Pix para o próprio CPF — `RN-LOG-06`)**: como **entregador**, quero sacar meu saldo disponível via Pix para a chave do meu próprio CPF com idempotência e confirmação imediata do comprovante.
- **US-LOG3-03 (App MAWI Entregador completo — `F5-APP-01`)**: como **entregador**, quero usar o app `apps/courier` para todo o meu dia: cadastro/documentos, ficar online, aceitar/recusar ofertas, fazer entrega com GPS e código e acompanhar/sacar meus ganhos.

## 3. Regras de negócio
- **RN-LOG3-01 (Livro-razão append-only e idempotente)**:
  - Toda movimentação grava uma entrada imutável em `couriers.ledger_entries` (`DeliveryCredit`, `WithdrawalDebit`, `WithdrawalReversal`, `ManualAdjustment`).
  - O evento `NetworkDeliveryCompletedIntegrationEvent` é processado de forma idempotente pela chave única `ReferenceKey = "delivery:{deliveryId}"` (reprocessar Outbox nunca duplica crédito).
- **RN-LOG-06 (Saque Pix exclusivo para o próprio CPF)**:
  - Valor mínimo de saque: **R$ 10,00** (`1000` centavos, configurável em `CourierWalletOptions`).
  - A chave Pix de destino é sempre o **CPF cadastrado do próprio entregador** (qualquer tentativa de sacar para chave/CPF diferente é recusada com `422 couriers.pix_must_match_cpf`).
  - Exige `Idempotency-Key` (ou referência única); debita saldo atomicamente sob controle de concorrência otimista/transacional (`saldo nunca fica negativo`).
  - Chama `ICourierPayoutGateway.SendPixAsync(...)`. Em falha técnica do provedor, grava `WithdrawalReversal` automático devolvendo o saldo e marca o saque como `Failed`.
- **RN-LOG3-02 (Métricas de ganho/hora — `docs/03 §6`)**:
  - `GET /api/v1/courier/wallet` retorna `AvailableCents`, `PendingCents`, `TotalEarned30dCents`, `OnlineHours30d`, `AverageEarningsPerHourCents` e últimas entradas do extrato.
- **RN-LOG3-03 (Estorno/ajuste operacional auditado)**:
  - Operador com `couriers.manage` pode lançar ajuste manual com motivo obrigatório, sempre registrado em `AuditTrail`.

## 4. Critérios de aceite (viram testes)
- **CA-LOG3-01 (Crédito automático e idempotente por corrida)**: **Dado** uma entrega da rede concluída com repasse de R$ 12,00, **quando** o evento Outbox é processado (uma ou duas vezes), **então** o saldo disponível do entregador aumenta exatamente R$ 12,00 sem duplicidade.
- **CA-LOG3-02 (Saque Pix para o próprio CPF e proteção contra saldo negativo — `RN-LOG-06`)**: **Dado** saldo de R$ 50,00, **quando** o entregador saca R$ 30,00 para seu próprio CPF, **então** o saldo cai para R$ 20,00 e o saque fica `completed`; tentar sacar para outro CPF falha (`422`) e tentar sacar R$ 25,00 (acima do saldo) falha (`409`).
- **CA-LOG3-03 (Estorno automático em falha do gateway)**: **Dado** uma falha simulada no `ICourierPayoutGateway`, **quando** o saque falha, **então** um lançamento `WithdrawalReversal` devolve integralmente o valor ao saldo do entregador.
- **CA-LOG3-04 (Isolamento)**: entregador A não consulta extrato/saldo nem saca da carteira do entregador B (`403`/`404`).

## 5. Desenho técnico
- Estende `Couriers` (`CouriersDbContext`, migração `AddCourierWalletAndPayouts`): entidades `CourierLedgerEntry`, `CourierPayout`, porta `ICourierPayoutGateway` + `SimulatedCourierPayoutGateway`.
- Endpoints:
  - Entregador (`/api/v1/courier/wallet/*`): `GET /` (resumo + saldo + ganho/hora + extrato), `GET /withdrawals`, `POST /withdrawals` (saque Pix idempotente).
  - Backoffice (`/api/v1/admin/couriers/*`, `couriers.manage`): `GET /withdrawals`, `POST /{courierId}/adjustments`.
- **App MAWI Entregador (`apps/courier` — Etapa 27 `F5-APP-01`)**:
  - Abas/telas: **Início / Entregas** (entregas da loja + alternar Online/Offline + card de oferta da Rede MAWI com countdown, coleta, bairro, distância e valor + botões Aceitar/Recusar + coleta/GPS/entrega), **Cadastro e documentos**, **Histórico** (sem endereço completo do cliente) e **Ganhos / Carteira** (saldo, extrato e botão Sacar por Pix).

## 6. Plano de testes
- Unidade (`Couriers.UnitTests`): saldo append-only, validação CPF no saque, cálculo de ganho/hora.
- Integração (`CourierWalletTests`): `CA_LOG3_01..04` + concorrência de saque simultâneo.
- E2E (`e2e/tests/courier-app-completo.spec.ts`): app `apps/courier` (web `:8083`) executando cadastro/aprovação, ficar online, receber oferta, aceitar, concluir entrega, consultar histórico anonimizado e sacar ganhos via Pix!

## 7. Tarefas
- [x] BE adicionar livro-razão, saques Pix, `ICourierPayoutGateway` simulado, consumer `NetworkDeliveryCompletedIntegrationEvent` e migração `AddCourierWalletAndPayouts`
- [x] BE `Couriers.UnitTests` + `CourierWalletTests` (`CA_LOG3_01..04`)
- [x] FE regenerar `@mawi-market/api-client` e construir telas completas no `apps/courier` (`F5-APP-01`) + seção de saques no `apps/backoffice`
- [x] QA criar o E2E `courier-app-completo.spec.ts` e validar unitários/checks frontend. A execução integrada requer Docker/ PostgreSQL.

## 8. Decisões em aberto (para aprovação do dono do produto)
1. **Valor mínimo de saque Pix**: **R$ 10,00** sem taxa de saque para o entregador (parametrizável em `CourierWalletOptions`). *(Recomendação: sim.)*
2. **Gateway Pix simulado até `ADR-005`**: usar `SimulatedCourierPayoutGateway` sobre `ICourierPayoutGateway`, trocando apenas o adaptador quando o PSP for escolhido. *(Recomendação: sim — desbloqueia 100% da F5 agora.)*

## 9. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-16 | 0.1 | Proposta inicial de carteira, ganhos e saque Pix do entregador + app completo (`F5-BE-03` + `F5-APP-01`, Etapas 26–27) | Antigravity |
| 2026-12-16 | 1.0 | Carteira, saque simulado, app do entregador, backoffice e testes implementados | Codex |
