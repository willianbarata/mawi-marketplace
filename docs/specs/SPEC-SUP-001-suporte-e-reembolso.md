# SPEC-SUP-001 — Suporte: chamados por pedido e reembolso manual auditado

Status: **Aprovada · implementada (v1.0)** (aprovada pelo dono em 2026-12-15)
Módulo: `support` · Fase: F2 (F2-BE-08) · Autor: Antigravity · Data: 2026-12-15
Specs relacionadas: [docs/20 §20.7](../20-nucleo.md), [docs/03 §1](../03-regulatorio.md), [SPEC-ORD-001](SPEC-ORD-001-pedido-delivery.md), [SPEC-PAY-001](SPEC-PAY-001-pagamentos.md), [SPEC-FIN-001](SPEC-FIN-001-financeiro-da-loja.md), [SPEC-AUD-001](SPEC-AUD-001-auditoria-e-registros-de-acesso.md)

## 1. Contexto e problema
Quando há problema em um pedido (item faltando, item errado, atraso, pedido não entregue ou cobrança indevida), o consumidor ainda não tem como abrir um chamado a partir do pedido, a loja não acompanha reclamações no Portal e o Backoffice só tem um formulário solto de estorno por ID de pedido (sem histórico, sem SLA e sem contexto da conversa).

Além disso, [docs/20 §20.7](../20-nucleo.md) exige controle de disputas com congelamento do valor (`RN-SUP-01`), prazo de resposta da loja de 48 h (`RN-SUP-02`), e integração limpa com o módulo `payments` e o extrato da loja (`SPEC-FIN-001`): qualquer reembolso parcial ou total feito a partir de um chamado deve sair do pagamento correto e refletir automaticamente no extrato financeiro da loja.

Atores: A02 consumidor (abre chamado no App MAWI e troca mensagens), A03 loja (dono/gerente/atendente acompanha e responde no Portal do Parceiro), operador de suporte no Backoffice (`support.read`, `support.manage`, mais `payments.refund` para estornar).

## 2. Histórias de usuário
- Como **consumidor**, quero abrir um chamado direto na tela do meu pedido relatando um problema e acompanhar as respostas do suporte e da loja.
- Como **dono/gerente/atendente da loja**, quero ver os chamados dos pedidos da minha loja no Portal do Parceiro e responder dentro do prazo de 48 h.
- Como **operador de suporte**, quero atender uma fila priorizada por SLA, registrar notas internas, decidir chamados e disparar reembolso total ou parcial auditado direto pelo chamado.

## 3. Regras de negócio
- **RN-SUP-01** (docs/20 §20.7): Abrir um chamado com valor em disputa em pedido pago online registra `disputed_cents` e publica `SupportDisputeOpenedIntegrationEvent` (e `SupportDisputeResolvedIntegrationEvent` ao fechar), marcando o valor como congelado até a decisão. (Com o PSP real do ADR-005, o congelamento bloqueia o repasse na subconta.)
- **RN-SUP-02** (docs/20 §20.7): A loja tem **48 horas** (`SellerReplyDueAt`) para responder ao chamado. Passado o prazo sem resposta da loja em chamado ainda aberto/aguardando loja, a rotina de SLA decide automaticamente a favor do consumidor (disparando o estorno do valor em disputa nos pedidos pagos online, ou registrando resolução a favor do consumidor para compensação quando pago na entrega), sempre gravando auditoria.
- **RN-SUP-03**: Apenas o **consumidor dono do pedido** pode abrir chamado para aquele pedido (`support.not_allowed`). Existe no máximo **um chamado aberto** por pedido (`support.already_open`). Para pedidos já entregues, a janela de abertura é de até **7 dias** após a entrega (`support.window_closed`); pedidos em andamento, cancelados ou recusados podem abrir imediatamente.
- **RN-SUP-04**: O chamado exige motivo estruturado (`item_missing`, `wrong_item`, `late_delivery`, `not_delivered`, `quality_issue`, `charge_issue`, `other`) e descrição (10..1000 caracteres). Mensagens podem ser enviadas pelo consumidor, pela loja ou pelo operador. O operador pode registrar **notas internas** (`internal = true`), que nunca são retornadas ao consumidor nem à loja.
- **RN-SUP-05**: **SLA da fila do Backoffice**: prazo de primeira resposta do suporte de **4 horas** (`FirstResponseDueAt`); a fila ordena chamados abertos por risco/estouro de SLA (`FirstResponseDueAt` / `SellerReplyDueAt` mais antigo primeiro) e sinaliza `slaBreached`.
- **RN-SUP-06**: **Reembolso manual auditado pelo chamado**: exige permissão `support.manage` + `payments.refund`, valor `> 0` e `<=` saldo reembolsável do pedido, e motivo obrigatório (5..300 caracteres). Em pedidos pagos online (`pix`/`card`), chama `IPaymentRefunds` no módulo `payments` (estorno com split proporcional, gerando `RefundCompletedIntegrationEvent` que entra automaticamente no extrato `finance` da Etapa 3). Toda decisão de chamado e todo reembolso gravam entrada na trilha imutável `IAuditTrail`.
- **RN-SUP-07**: **Isolamento e papéis**: no Portal do Parceiro, apenas `owner`, `manager` e `attendant` acessam e respondem chamados da própria loja (`403` para cozinha, financeiro e entregador). Loja A nunca acessa chamados da loja B (`IOwnedBySeller` + `SellerIsolationTests`). Consumidor só vê e comenta nos próprios chamados.

## 4. Critérios de aceite (viram testes)
- **CA-SUP-01**: **Dado** um pedido do consumidor, **quando** ele abre um chamado com motivo `item_missing` e descrição válida, **então** o chamado nasce `open` com `FirstResponseDueAt` (+4 h) e `SellerReplyDueAt` (+48 h), visível para o consumidor, a loja e a fila do Backoffice.
- **CA-SUP-02**: **Dado** um pedido de outro consumidor, **quando** um terceiro tenta abrir ou consultar chamado, **então** recebe `403/404`; **dado** um pedido que já tem chamado aberto, **quando** o consumidor tenta abrir outro, **então** recebe `support.already_open` (`409`).
- **CA-SUP-03**: **Dado** um chamado aberto, **quando** a loja responde, o registro marca `sellerRepliedAt` (retirando do risco de expiração de 48 h); **quando** o operador grava uma nota interna, **então** a nota aparece no Backoffice e **nunca** aparece nas respostas do consumidor nem da loja.
- **CA-SUP-04**: **Dado** um pedido pago via Pix de R$ 100,00 (comissão 10%) com chamado aberto, **quando** o operador dispara reembolso parcial de R$ 30,00 com motivo obrigatório, **então** o estorno sai do pagamento correto no `payments` (R$ 27,00 loja + R$ 3,00 MAWI), fica vinculado e auditado no chamado e **aparece no extrato financeiro da loja (`finance`, Etapa 3)** com líquido R$ 63,00.
- **CA-SUP-05** (`RN-SUP-01` e `RN-SUP-02`): **Dado** um chamado com valor em disputa de R$ 30,00 em pedido Pix sem resposta da loja após 48 h, **quando** a rotina `ProcessSupportSla` executa, **então** o chamado é resolvido automaticamente a favor do consumidor, o estorno de R$ 30,00 é executado no `payments` (refletindo no extrato) e o valor congelado é liberado com auditoria.
- **CA-SUP-06**: **Dado** um pedido sem motivo informado ou com valor de reembolso acima do saldo reembolsável, **quando** o operador tenta estornar pelo chamado, **então** recebe erro de validação (`400`); **dado** um operador sem permissão `payments.refund`, recebe `403`.
- **CA-SUP-07**: **Dado** um chamado da loja A, **quando** a loja B tenta listar, visualizar ou responder, **então** não vê nem consegue responder (`404`/`[]`, coberto também por `SellerIsolationTests`); cozinha ou entregador da loja A recebem `403`.

## 5. Fora do escopo
- Upload de fotos/evidências no chamado (pode ser adicionado em v1.1 reaproveitando `IFileStorage`).
- Chamados de anúncios/pagamento protegido do Desapega (F4/F7 — mesmo módulo, nova origem).
- Macros configuráveis no Backoffice e integração com WhatsApp de suporte (F2-PR-01).
- Bloqueio real de repasse na subconta do PSP (entra com o adaptador do PSP no ADR-005).

## 6. Plano técnico

### 6.1 Domínio
Schema `support`, em `Mawi.Market.Modules.Support.Domain`:
- `SupportTicket` (`AggregateRoot<Guid>`, `IOwnedBySeller`): `OrderId`, `OrderNumber`, `CustomerId`, `SellerId`, `PaymentMethod`, `OrderTotalCents`, `Reason` (`item_missing`, `wrong_item`, `late_delivery`, `not_delivered`, `quality_issue`, `charge_issue`, `other`), `Status` (`Open` | `WaitingSeller` | `WaitingCustomer` | `Resolved` | `Closed`), `Resolution` (`None` | `FavorCustomer` | `FavorSeller` | `PartialRefund` | `SlaAutoFavorCustomer`), `DisputedCents`, `DisputeFrozen` (bool), `RefundedCents`, `LastRefundId?`, `FirstResponseDueAt`, `FirstRespondedAt?`, `SellerReplyDueAt`, `SellerRepliedAt?`, `OpenedAt`, `ResolvedAt?`, `ResolvedBy?`, `ResolutionNote?`, `Messages` (`List<TicketMessage>` em jsonb).
- `TicketMessage` (record em jsonb): `Id`, `AuthorAccountId`, `AuthorRole` (`customer` | `seller` | `operator` | `system`), `AuthorLabel`, `Body`, `Internal` (bool), `SentAt`.
- Invariantes: não aceita mensagem/reembolso depois de fechado (`Closed`), reembolso acumulado respeita `OrderTotalCents`, notas internas só por `operator`.

### 6.2 Aplicação
- **Consumidor**:
  - `OpenSupportTicketCommand(OrderId, Reason, Description, DisputedCents?)` — valida via `IOrderSupport` (dono, janela de 7 dias pós-entrega), impede 2º chamado aberto, calcula SLAs (+4 h / +48 h), congela disputa se `DisputedCents > 0` e online, publica `SupportTicketOpenedIntegrationEvent` e `SupportDisputeOpenedIntegrationEvent`.
  - `ListMySupportTicketsQuery(OrderId?)` e `GetMySupportTicketQuery(TicketId)` (filtra `Internal == false`).
  - `PostCustomerTicketMessageCommand(TicketId, Body)`.
- **Loja (Portal do Parceiro — `owner`, `manager`, `attendant`)**:
  - `ListSellerSupportTicketsQuery(Status?)` e `GetSellerSupportTicketQuery(TicketId)` (filtra `Internal == false`).
  - `PostSellerTicketMessageCommand(TicketId, Body)` — marca `SellerRepliedAt` na primeira resposta da loja.
- **Backoffice (`support.read`, `support.manage`, `payments.refund`)**:
  - `ListAdminSupportTicketsQuery(Status?, SellerId?, BreachedOnly?)` — fila ordenada por prioridade de SLA.
  - `GetAdminSupportTicketQuery(TicketId)` — visão completa (inclui notas internas).
  - `PostAdminTicketMessageCommand(TicketId, Body, Internal)` — marca `FirstRespondedAt` se não interna e ainda não respondido.
  - `RefundSupportTicketCommand(TicketId, AmountCents, Reason, CloseTicket)` — exige `support.manage` + `payments.refund`; chama `IPaymentRefunds.RefundAsync` em pedidos online, registra reembolso + `IAuditTrail` + mensagem de sistema.
  - `ResolveSupportTicketCommand(TicketId, Resolution, Note)` — resolve/fecha o chamado, libera congelamento de disputa (`SupportDisputeResolvedIntegrationEvent`) e grava `IAuditTrail`.
- **Rotina de SLA (`RN-SUP-02`)**:
  - `ProcessSupportSlaCommand` + `SupportSlaJob` (a cada 5 minutos quando `Outbox:Enabled`): busca chamados abertos cujo `SellerReplyDueAt <= now` e `SellerRepliedAt == null`; decide a favor do consumidor, executa estorno via `IPaymentRefunds` se online (`DisputedCents > 0 ? DisputedCents : OrderTotalCents`), libera congelamento e grava `IAuditTrail`.

### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| POST | `/api/v1/me/orders/{orderId}/support` | consumidor | support | **Idempotency-Key** | 201 `SupportTicketDto` |
| GET | `/api/v1/me/support/tickets` | consumidor | support | — | 200 `SupportTicketSummaryDto[]` |
| GET | `/api/v1/me/support/tickets/{id}` | consumidor | support | — | 200 `SupportTicketDto` |
| POST | `/api/v1/me/support/tickets/{id}/messages` | consumidor | support | **Idempotency-Key** | 200 `SupportTicketDto` |
| GET | `/api/v1/seller/support/tickets` | dono/gerente/atendente | support | — | 200 `SupportTicketSummaryDto[]` |
| GET | `/api/v1/seller/support/tickets/{id}` | dono/gerente/atendente | support | — | 200 `SupportTicketDto` |
| POST | `/api/v1/seller/support/tickets/{id}/messages` | dono/gerente/atendente | support | **Idempotency-Key** | 200 `SupportTicketDto` |
| GET | `/api/v1/admin/support/tickets` | `support.read` | support | — | 200 `AdminSupportTicketSummaryDto[]` |
| GET | `/api/v1/admin/support/tickets/{id}` | `support.read` | support | — | 200 `AdminSupportTicketDto` |
| POST | `/api/v1/admin/support/tickets/{id}/messages` | `support.manage` | support | **Idempotency-Key** | 200 `AdminSupportTicketDto` |
| POST | `/api/v1/admin/support/tickets/{id}/refund` | `support.manage` + `payments.refund` | support | **Idempotency-Key** | 200 `AdminSupportTicketDto` |
| POST | `/api/v1/admin/support/tickets/{id}/resolve` | `support.manage` | support | sim | 200 `AdminSupportTicketDto` |

### 6.4 Banco
Schema `support`:
- `tickets` (`seller_id` com filtro global `IOwnedBySeller`, `messages` em `jsonb`, índices em `(order_id)`, `(customer_id, opened_at desc)`, `(seller_id, status, opened_at desc)`, `(status, seller_reply_due_at)`).
- `outbox_messages` e `outbox_consumers`.
- Migração `InitialSupport`.

### 6.5 Integrações e eventos
- `Ordering.Contracts`: adiciona `OrderForSupport` + `IOrderSupport` (retorna dados do pedido + `DeliveredAt`).
- `Payments.Contracts`: adiciona `IPaymentRefunds` (`RefundForSupportAsync(orderId, amountCents, reason)` retornando `Result<SupportRefundResult>`) reutilizando a lógica já existente de `Refunds.RefundAsync` (split proporcional + `RefundCompletedIntegrationEvent` → entra automaticamente no `finance`).
- `Support.Contracts`: publica `SupportTicketOpenedIntegrationEvent`, `SupportDisputeOpenedIntegrationEvent`, `SupportDisputeResolvedIntegrationEvent`.
- `DemoData`: Olívia (`11900000001`) recebe `support.read` e `support.manage` (já possui `payments.refund`).

### 6.6 Frontend
- **App MAWI** (`apps/mobile/app/order/[id].tsx`): seção "Precisa de ajuda?" na tela do pedido para abrir chamado (motivo, valor opcional em disputa e descrição), ver status e trocar mensagens no chamado aberto.
- **Portal do Parceiro** (`apps/partner-web`): aba **Suporte** (`owner`, `manager`, `attendant`) listando chamados dos pedidos da loja com contagem/alerta do prazo de 48 h e formulário de resposta.
- **Backoffice** (`apps/backoffice`): aba **Suporte** com fila ordenada por SLA (badge de atraso/prazo), thread de mensagens com opção de **Nota interna**, formulário de **Reembolso parcial/total** vinculado ao chamado e botão **Resolver chamado**.

### 6.7 Segurança e LGPD
- Notas internas jamais vazam para DTOs de consumidor ou loja.
- Telefone/endereço do consumidor não são expostos além do primeiro nome no chamado da loja.
- Todo reembolso e resolução são registrados em `IAuditTrail` com operador, motivo e valores.
- Endpoints `/seller/support/*` cobertos por `SellerIsolationTests`.

### 6.8 Observabilidade
- Métricas (`Meter` `Mawi.Market.Support`): chamados abertos por motivo, tempo até primeira resposta, estouros de SLA de 48 h e reembolsos emitidos pelo suporte.

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| RN-SUP-01/02/06 | Unidade | `RN_SUP_01_Disputa_congela_e_RN_SUP_02_Prazo_48h_resolve_a_favor_do_consumidor` |
| CA-SUP-01..07 | Integração | `CA_SUP_01_...` a `CA_SUP_07_...` + `SellerIsolationTests` |
| Fluxo | E2E | `suporte.spec.ts` (pedido Pix → consumidor abre chamado → loja responde → operador faz estorno parcial no Backoffice → estorno aparece no extrato Financeiro do Portal) |

## 8. Tarefas
- [x] BE adicionar `IOrderSupport` (`Ordering`) e `IPaymentRefunds` (`Payments`)
- [x] BE módulo `support` (domínio, aplicação, SLA job, infraestrutura, migração `InitialSupport` e API)
- [x] BE testes unitários, `CA-SUP-01..07` (incluindo integração com extrato `finance`), arquitetura e `SellerIsolationTests`
- [x] FE regenerar `api-client`, textos pt-BR em `packages/i18n`, telas de suporte no App MAWI, Portal do Parceiro e Backoffice
- [x] QA teste E2E `suporte.spec.ts` + verificação completa (`dotnet test` + `turbo run lint typecheck test`)

## 9. Decisões aprovadas (2026-12-15)
1. **Prazos de SLA**: primeira resposta do Backoffice em **4 horas** (`Support:FirstResponseSlaHours = 4`) e prazo de resposta da loja em **48 horas** (`RN-SUP-02`, `Support:SellerReplySlaHours = 48`).
2. **Janela pós-entrega**: abertura de chamado até **7 dias** após a entrega (`Support:OpenWindowDays = 7`, alinhado ao CDC).
3. **Decisão automática após 48 h sem resposta da loja (`RN-SUP-02`)**: em pedidos pagos online, a rotina `SupportSlaJob` executa o estorno do valor em disputa (ou total do pedido) automaticamente com auditoria; em pedidos pagos na entrega, resolve a favor do consumidor para compensação/ajuste financeiro.
4. **Permissões no Backoffice**: `support.read`, `support.manage`, exigindo também `payments.refund` para emitir reembolso pelo chamado (Olívia já recebe todas no `seed-demo`).

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial para aprovação | Antigravity |
| 2026-12-15 | 1.0 | Aprovada pelo dono e implementada: `IOrderSupport`, `IPaymentRefunds`, módulo `support` com SLA 4h/48h, congelamento de disputa, notas internas, reembolso auditado refletido no extrato `finance`, telas no App MAWI/Portal/Backoffice, 2 unitários + `CA-SUP-01..07` + isolamento + E2E `suporte.spec.ts` | Antigravity |
