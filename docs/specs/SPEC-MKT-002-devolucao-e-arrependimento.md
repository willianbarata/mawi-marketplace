# SPEC-MKT-002 — Prazo de aceite em Lojas, devolução e direito de arrependimento

Status: **Aprovada · implementada (v1.0)** (dono do produto, 2026-12-15)
Módulo: `ordering` (com integração em `payments`, `catalog`, `web` e `partner-web`) · Fase: F3 (Bloco B — Etapa 13, `F3-BE-02`) · Autor: Antigravity · Data: 2026-12-15
Specs relacionadas: [SPEC-MKT-001](SPEC-MKT-001-carrinho-multiloja-e-recusa-parcial.md), [SPEC-ORD-001](SPEC-ORD-001-pedido-delivery.md), [SPEC-PAY-001](SPEC-PAY-001-pagamentos.md), [SPEC-SUP-001](SPEC-SUP-001-suporte-e-reembolso.md), [docs/31 §3–5](../31-marketplace-lojas.md), [docs/03 §1](../03-regulatorio.md), [docs/60 §2](../60-testes-qualidade.md) (E2E fluxo 7)

## 1. Contexto e problema
Com o catálogo de varejo (`SPEC-CAT-002`) e o carrinho multi-loja (`SPEC-MKT-001`) prontos, faltam dois pilares operacionais e regulatórios obrigatórios de **Lojas (F3)**:
1. **Prazo de aceite próprio para Lojas (`RN-MKT-05`, `CA-MKT-04`)**: enquanto restaurantes na Entrega têm 8 minutos para aceitar, lojas de varejo operam em ritmo de comércio local (padrão de **2 horas** configurável). Se a loja não aceitar no prazo, o pedido expira automaticamente, o pagamento é estornado, o estoque é liberado e a expiração conta no **indicador de cancelamento da loja**.
2. **Trocas, devoluções e direito de arrependimento (`RN-MKT-07`, `CA-MKT-03`, CDC art. 49)**: em compras de varejo fora do estabelecimento, o consumidor tem direito legal de desistir em até **7 dias corridos do recebimento** com **aprovação automática** e **reembolso integral** (incluindo frete de entrega; frete de devolução por conta da loja). Para defeito ou item errado, o consumidor solicita devolução com motivo e fotos, a loja avalia e combina a logística reversa simples (devolução na loja ou coleta pela loja), e o reembolso sai na confirmação de recebimento pela loja — ou **automaticamente após 7 dias sem resposta da loja**.
3. **Fechamento da retirada na loja (`pickup`)**: subpedidos de varejo em modo `pickup` não têm entregador; a loja precisa confirmar a retirada no Portal informando o código de 4 dígitos do consumidor (`Ready → Delivered`), habilitando o ciclo pós-entrega (avaliação e devolução).

Atores envolvidos (`docs/01`):
- **A01 (Consumidor)**: solicita devolução/arrependimento com motivo e fotos opcionais, acompanha instruções de logística reversa e recebe o reembolso.
- **A03/A04/A05 (Equipe da loja)**: acompanha indicador de cancelamento/expiração, confirma retirada com código, analisa pedidos de devolução por defeito, informa instruções de devolução/coleta e confirma o recebimento do item (disparando o reembolso).

Regulatório (`docs/03 §1`):
- **CDC art. 49**: arrependimento em até 7 dias corridos a contar da entrega (`FinishedAt`) para pedidos de **Lojas** (não aplicável a itens perecíveis de Entrega). Reembolso integral, sem custo de frete de retorno ao consumidor.

## 2. Histórias de usuário
- **US-MKT2-01 (Prazo de aceite em Lojas)**: como **consumidor**, quero que meu pedido em loja de varejo seja cancelado e estornado automaticamente se a loja não aceitar dentro do prazo (padrão 2 h), sem que eu fique esperando indefinidamente.
- **US-MKT2-02 (Indicador da loja)**: como **dono/gerente da loja**, quero ver meu indicador de cancelamento/expiração (últimos 30 dias) e confirmar a retirada de pedidos `pickup` com o código de 4 dígitos do cliente.
- **US-MKT2-03 (Arrependimento automático)**: como **consumidor**, quero pedir arrependimento em até 7 dias após receber um pedido de Lojas e ter a devolução aprovada na hora, com garantia de reembolso ao devolver ou em até 7 dias sem resposta da loja.
- **US-MKT2-04 (Devolução por defeito com fotos)**: como **consumidor**, quero anexar fotos e descrever um defeito ou item errado para solicitar devolução ou reembolso.
- **US-MKT2-05 (Logística reversa e recebimento)**: como **loja**, quero combinar a devolução (entrega na loja ou coleta) e confirmar o recebimento do produto (opcionalmente retornando ao estoque) para liberar o reembolso ao cliente.

## 3. Regras de negócio
- **RN-MKT-05 (Prazo de aceite em Lojas)**: pedidos de Lojas (`CheckoutId != null` ou contendo itens com `VariantId != null`) recebem `AcceptDeadline = paidAt + MarketAcceptMinutes` (parâmetro em `OrderingOptions`, padrão **120 min = 2 h**). Pedidos da Entrega continuam usando `AcceptMinutes = 8 min`.
- **RN-MKT2-01 (Expiração e indicador de cancelamento)**: vencido `AcceptDeadline`, `ProcessOrderTimeoutsCommand` expira o pedido (`Expired`), libera reserva/devolve estoque, estorna o pagamento (inclusive atualizando `CheckoutCharge` em checkout multi-loja) e contabiliza na métrica de cancelamento da loja (`SellerOrderMetrics`: total de pedidos, recusados, cancelados pela loja, expirados e taxa % nos últimos 30 dias).
- **RN-MKT2-02 (Confirmação de retirada `pickup`)**: em subpedidos com `FulfillmentMode == Pickup` no status `Ready`, a loja (`owner`/`manager`/`attendant`) confirma a retirada via `POST /api/v1/seller/orders/{id}/pickup-confirm` informando o `code` de 4 dígitos (`Order.DeliveryCode`). Código incorreto retorna `400` (`ordering.invalid_pickup_code`); código válido marca `Delivered` (`FinishedAt = now`).
- **RN-MKT-07 (Direito de arrependimento — CDC art. 49)**:
  - Elegível apenas para pedidos de **Lojas** (`CheckoutId != null` ou linhas com `VariantId != null`) com status `Delivered` há no máximo **7 dias corridos** (`now <= FinishedAt + 7d`).
  - Motivo `regret`: criado já com status **`approved`** (aprovação automática), reembolso integral (`order.TotalCents`, incluindo frete original quando devolução total) e `StoreConfirmDeadline = now + 7d`.
  - Custo de devolução é sempre por conta da loja (`ReturnShippingCostCents = 0` para o consumidor).
- **RN-MKT2-03 (Devolução por defeito / item errado)**:
  - Motivos `defect` e `wrong_item`: janela padrão de **30 dias** após `FinishedAt` (CDC art. 26 para não duráveis; casos acima de 30 dias seguem pelo suporte `SPEC-SUP-001`).
  - Exigem descrição (10 a 1000 caracteres) e aceitam até **4 fotos** (JPEG/PNG/WebP, máx. 5 MB cada).
  - Criado com status **`requested`**; a loja tem **48 horas** (`StoreReviewDeadline`) para aprovar (definindo instruções de logística reversa) ou recusar com motivo. Sem resposta em 48 h, é **aprovado automaticamente** pela rotina de prazos.
  - Se a loja recusar, o consumidor é orientado a abrir mediação no suporte (`SPEC-SUP-001`).
- **RN-MKT2-04 (Logística reversa simples e auto-reembolso em 7 dias)**:
  - Ao aprovar (automaticamente ou pela loja), o pedido de devolução carrega a modalidade (`drop_off_store` — devolução na loja, ou `store_pickup` — coleta combinada pela loja) e o campo de instruções da loja (`ReverseInstructions`, até 500 caracteres).
  - O consumidor pode registrar a entrega/envio do item (`mark-returned`), e a loja confirma o recebimento (`confirm-receipt`, com flag opcional `restock: bool` para repor o estoque no `catalog`).
  - Na confirmação do recebimento pela loja **OU** ao vencer `StoreConfirmDeadline` (**7 dias corridos** sem resposta da loja após aprovação), o status muda para **`refunded`** e o sistema executa `Money.RefundAsync` pelo valor da devolução, refletindo no `CheckoutCharge` e no extrato `finance`.
- **RN-MKT2-05 (Unicidade)**: apenas 1 solicitação de devolução ativa/concluída por pedido (`409 ordering.return_already_exists` se tentar duplicar).

## 4. Critérios de aceite
- **CA-MKT-03**: **Dado** um pedido de Lojas entregue há 5 dias, **quando** o consumidor solicita devolução por `regret` (arrependimento), **então** a devolução é aprovada automaticamente (`approved`) e o reembolso integral é disparado quando a loja confirma o recebimento — ou automaticamente após 7 dias sem resposta da loja (`refunded`), refletindo no pagamento e no extrato financeiro.
- **CA-MKT-04**: **Dado** um pedido de Lojas pago que não é aceito dentro do prazo (`MarketAcceptMinutes`, padrão 2 h), **quando** o prazo vence, **então** o pedido muda para `expired`, o pagamento é estornado integralmente, o estoque é restaurado e o evento conta no indicador de cancelamento da loja (`GET /api/v1/seller/orders/metrics`).
- **CA-MKT2-05**: **Dado** um pedido de Lojas entregue há 8 dias, **quando** o consumidor tenta pedir `regret` (arrependimento), **então** a API recusa com `409 ordering.regret_window_closed`; **e dado** um pedido de Entrega (restaurante), **quando** tenta pedir `regret`, **então** a API recusa com `409 ordering.return_not_eligible`.
- **CA-MKT2-06**: **Dado** um pedido de Lojas entregue, **quando** o consumidor abre devolução por `defect` com foto anexa, **então** a foto é armazenada com acesso restrito (consumidor/loja/suporte), a loja aprova com instruções de coleta e, ao confirmar recebimento com `restock: true`, o reembolso sai e o estoque da variação é reposto.
- **CA-MKT2-07**: **Dado** um subpedido em modo `pickup` no status `ready`, **quando** a loja confirma a retirada com o código de 4 dígitos correto, **então** o pedido vai para `delivered` (com `FinishedAt`); código incorreto é recusado com `400`.
- **CA-MKT2-08**: **Isolamento**: loja A nunca vê, aprova, recusa ou lê fotos da devolução da loja B (`404`); consumidor B nunca abre nem consulta devolução de pedido do consumidor A (`404`).

## 5. Fora de escopo
- Etiquetas dos Correios / transportadoras nacionais e coleta automatizada pela rede MAWI de entregadores (entra na F5).
- Troca direta por outro SKU sem reembolso (no MVP toda devolução concluída gera reembolso e o consumidor compra novamente).
- Cálculo de prazo considerando feriados municipais no calendário da loja (usa janela contínua de `MarketAcceptMinutes` a partir da confirmação do pagamento, com loja já validada como aberta na compra).

## 6. Desenho técnico

### 6.1 Domínio
**`Ordering.Domain`**:
- Novo arquivo `ReturnModel.cs`:
  - `ReturnReason`: `Regret`, `Defect`, `WrongItem`.
  - `ReturnStatus`: `Requested`, `Approved`, `ItemReturned`, `Refunded`, `Rejected`.
  - `ReverseLogisticsMode`: `DropOffStore`, `StorePickup`.
  - `ReturnItem(Guid OrderLineId, Guid? VariantId, string Name, int Quantity, long AmountCents)`.
  - `ReturnPhoto(Guid Id, string StorageKey, string ThumbKey, string ContentType)`.
  - `ReturnRequest : AggregateRoot<Guid>, IOwnedBySeller`:
    - `OrderId` (unique), `CheckoutId`, `SellerId`, `CustomerId`, `OrderNumber`, `SellerName`
    - `Reason`, `Status`, `LogisticsMode`, `Description`, `ReverseInstructions`, `SellerDecisionReason`
    - `Items` (jsonb), `Photos` (jsonb), `RefundAmountCents`, `Restocked`
    - `RequestedAt`, `ApprovedAt`, `StoreReviewDeadline`, `StoreConfirmDeadline`, `ReturnedAt`, `ResolvedAt`
    - Métodos: `Create(...)` (já aprova automaticamente em `Regret`), `AddPhoto(...)`, `Approve(...)`, `AutoApprove(...)`, `Reject(...)`, `UpdateLogistics(...)`, `MarkItemReturned(...)`, `ConfirmReceiptAndRefund(...)`, `AutoRefundOnTimeout(...)`.
- `OrderingModel.cs`:
  - `Order.ConfirmPickup(string code, Guid by, DateTimeOffset now)` — valida `FulfillmentMode == Pickup`, `Status == Ready`, e `DeliveryCode == code`, transicionando para `Delivered` (`FinishedAt = now`).
  - `Order.IsRetail => CheckoutId is not null || Lines.Any(l => l.VariantId is not null)`.
  - `OrderingErrors`: `InvalidPickupCode`, `ReturnNotFound`, `ReturnAlreadyExists`, `ReturnNotEligible`, `RegretWindowClosed`, `ReturnWindowClosed`, `ReturnDescriptionRequired`, `ReturnTooManyPhotos`, `ReturnInvalidTransition`.

**`Catalog.Contracts` + `Catalog.Infrastructure`**:
- Estender `IInventoryService` com `Task RestockAsync(Guid sellerId, IReadOnlyList<StockReservationLine> lines, CancellationToken ct)` (soma atômica em `stock_on_hand` quando a loja marca `restock = true` no recebimento da devolução ou quando um pedido já pago expira sem aceite). *Obs.: `ReleaseAsync` já devolve reservas não confirmadas; quando um pedido já pago (`CommitAsync`) é expirado ou recusado, vamos garantir que `ReleaseAsync` ou `RestockAsync` restaure o estoque corretamente.*

### 6.2 Aplicação
**`Ordering.Application`**:
- `OrderingOptions`: adicionar `MarketAcceptMinutes = 120`, `RegretWindowDays = 7`, `DefectWindowDays = 30`, `ReturnStoreReviewHours = 48`, `ReturnStoreConfirmDays = 7`.
- `OrderPayments.MarkPaidAsync` e `MarkCheckoutPaidAsync`: passam `order.IsRetail ? options.MarketAcceptMinutes : options.AcceptMinutes` para `order.MarkPaid(...)`.
- `ConfirmPickupCommand(Guid OrderId, string Code)` → `SellerOrderDto`.
- `GetSellerOrderMetricsQuery(int Days = 30)` → `SellerOrderMetricsDto(Days, TotalOrders, RejectedOrders, CancelledByStoreOrders, ExpiredOrders, CancellationRatePercent)`.
- Casos de uso de devolução (`ReturnUseCases.cs`):
  - Consumidor: `RequestReturnCommand`, `UploadReturnPhotoCommand`, `GetMyOrderReturnQuery`, `ListMyReturnsQuery`, `MarkReturnSentCommand`.
  - Loja: `ListSellerReturnsQuery`, `GetSellerReturnQuery`, `ApproveReturnCommand`, `RejectReturnCommand`, `UpdateReturnLogisticsCommand`, `ConfirmReturnReceiptCommand`.
  - Foto protegida: `GetReturnPhotoQuery(Guid ReturnId, Guid PhotoId)` (autoriza consumidor dono, equipe da loja ou permissão `support.read`).
- `ProcessOrderTimeoutsHandler`:
  - Além de expirar pedidos vencidos (usando `AcceptDeadline`), processa:
    1. Devoluções `Requested` com `StoreReviewDeadline <= now` → `AutoApprove` (define `StoreConfirmDeadline = now + 7d`).
    2. Devoluções `Approved`/`ItemReturned` com `StoreConfirmDeadline <= now` → `AutoRefundOnTimeout` + `Money.RefundAsync`!

### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| `POST` | `/api/v1/seller/orders/{id}/pickup-confirm` | equipe loja | `ordering` | sim | `200 SellerOrderDto` / `400` / `409` |
| `GET` | `/api/v1/seller/orders/metrics` | equipe loja | `ordering` | sim | `200 SellerOrderMetricsDto` |
| `POST` | `/api/v1/me/orders/{orderId}/return` (`Idempotency-Key`) | consumidor | `ordering` | sim | `201 ReturnDto` / `400` / `409` |
| `GET` | `/api/v1/me/orders/{orderId}/return` | consumidor | `ordering` | sim | `200 ReturnDto` / `404` |
| `GET` | `/api/v1/me/returns` | consumidor | `ordering` | sim | `200 ReturnDto[]` |
| `POST` | `/api/v1/me/returns/{id}/photos` | consumidor | `ordering` | não | `200 ReturnDto` / `400` |
| `POST` | `/api/v1/me/returns/{id}/mark-returned` | consumidor | `ordering` | sim | `200 ReturnDto` / `409` |
| `GET` | `/api/v1/returns/{id}/photos/{photoId}` | dono/loja/suporte | `ordering` | sim | `200 image/*` / `404` |
| `GET` | `/api/v1/seller/returns` e `/api/v1/seller/returns/{id}` | equipe loja | `ordering` | sim | `200 ReturnDto[]` / `ReturnDto` |
| `POST` | `/api/v1/seller/returns/{id}/approve` | gerente/dono | `ordering` | sim | `200 ReturnDto` |
| `POST` | `/api/v1/seller/returns/{id}/reject` | gerente/dono | `ordering` | sim | `200 ReturnDto` |
| `PUT` | `/api/v1/seller/returns/{id}/logistics` | gerente/dono | `ordering` | sim | `200 ReturnDto` |
| `POST` | `/api/v1/seller/returns/{id}/confirm-receipt` (`Idempotency-Key`) | gerente/dono | `ordering` | sim | `200 ReturnDto` |

### 6.4 Banco
Migração aditiva no schema `ordering` (`AddReturnsAndMetrics`):
- `ordering.return_requests`: `id` (PK), `order_id` (unique), `checkout_id` (nullable), `seller_id` (índice), `customer_id` (índice), `order_number`, `seller_name` (120), `reason` (20), `status` (20), `logistics_mode` (20), `description` (1000), `reverse_instructions` (500), `seller_decision_reason` (300), `items` (jsonb), `photos` (jsonb), `refund_amount_cents`, `restocked` (bool), `requested_at`, `approved_at`, `store_review_deadline`, `store_confirm_deadline`, `returned_at`, `resolved_at`.
- Índices: `(seller_id, status, requested_at)`, `(customer_id, requested_at)`, `(status, store_review_deadline)`, `(status, store_confirm_deadline)`.

### 6.5 Integrações e eventos
- Reembolso de devolução chama `IPaymentRefunds.RefundAsync` via `Money.RefundAsync`, disparando `RefundCompletedIntegrationEvent` automaticamente para `finance` e atualizando `CheckoutCharge`.
- Reposição opcional de estoque chama `IInventoryService.RestockAsync`.
- `OrderStatusChangedIntegrationEvent` continua sendo publicado na confirmação de retirada e na expiração.

### 6.6 Frontend
Todas as strings em `packages/i18n/src/pt-BR.ts`, cores via `@mawi-market/tokens`:
- **Site (`apps/web`)**:
  - Em `/pedidos/[id]`: para pedidos de Lojas entregues, seção **Devolução / Arrependimento** (formulário com motivo `Arrependimento (até 7 dias)` / `Defeito` / `Item errado`, descrição, upload de foto opcional, modalidade `Devolver na loja` / `Coleta pela loja`; após criado, exibe status, instruções da loja, botão "Já entreguei/enviei o item" e confirmação de reembolso).
- **Portal do Parceiro (`apps/partner-web`)**:
  - Em `OrdersTab`: card compacto com indicador de cancelamento/expiração nos últimos 30 dias (`CA-MKT-04`) e campo de código + botão **Confirmar retirada** para pedidos `pickup` no status `ready`.
  - Nova aba **Devoluções** (`ReturnsTab.tsx` em `StorePortal.tsx`): lista devoluções da loja com fotos, ações **Aprovar** / **Recusar**, campo de instruções de logística reversa e botão **Confirmar recebimento e reembolsar** (com opção de repor estoque).

### 6.7 Segurança e LGPD
- `ReturnRequest` implementa `IOwnedBySeller` (filtro global automático no `OrderingDbContext`).
- Fotos armazenadas em prefixo privado `returns/...` e servidas somente mediante validação de vínculo (consumidor dono, membro da loja ou operador com `support.read`).
- `Idempotency-Key` obrigatório em `POST /me/orders/{orderId}/return` e `POST /seller/returns/{id}/confirm-receipt`.

### 6.8 Observabilidade
- Logs estruturados na abertura de devolução (`returnId`, `orderId`, `reason`, `autoApproved`), confirmação de recebimento/reembolso e auto-reembolso por vencimento dos 7 dias.

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| RN-MKT-05/07 | Unidade (`Ordering` / testes de domínio) | Máquina de estados de `ReturnRequest` (arrependimento auto-aprovado, defeito, janelas de 7/30 dias, `ConfirmPickup`) |
| CA-MKT-03 | Integração (`ReturnsAndAcceptTimeoutTests`) | `CA_MKT_03_Arrependimento_em_5_dias_aprova_automatico_e_reembolsa_no_recebimento_ou_apos_7_dias` |
| CA-MKT-04 | Integração (`ReturnsAndAcceptTimeoutTests`) | `CA_MKT_04_Pedido_de_lojas_nao_aceito_no_prazo_expira_estorna_e_conta_no_indicador_da_loja` |
| CA-MKT2-05 | Integração (`ReturnsAndAcceptTimeoutTests`) | `CA_MKT2_05_Arrependimento_apos_7_dias_ou_em_pedido_de_entrega_e_recusado` |
| CA-MKT2-06 | Integração (`ReturnsAndAcceptTimeoutTests`) | `CA_MKT2_06_Devolucao_por_defeito_com_foto_logistica_reversa_e_reposicao_de_estoque` |
| CA-MKT2-07 | Integração (`ReturnsAndAcceptTimeoutTests`) | `CA_MKT2_07_Confirmacao_de_retirada_pickup_valida_codigo_e_conclui_entrega` |
| CA-MKT2-08 | Integração (`ReturnsAndAcceptTimeoutTests` + `SellerIsolationTests`) | `CA_MKT2_08_Isolamento_de_devolucoes_e_fotos_entre_lojas_e_consumidores` |
| E2E fluxo 7 (`docs/60 §2`) | E2E Playwright | `e2e/tests/devolucao-arrependimento.spec.ts` (compra em Loja → retirada confirmada com código → arrependimento em `/pedidos/[id]` → aprovação automática → loja confirma recebimento na aba Devoluções → reembolsado) |

## 8. Tarefas
- [x] BE `Catalog.Contracts` + `Catalog.Infrastructure`: `RestockAsync` em `IInventoryService` (e restauração ao expirar/recusar pedido já pago)
- [x] BE `Ordering.Domain`: `ReturnRequest`, `ReturnReason`, `ReturnStatus`, `ReverseLogisticsMode`, `Order.ConfirmPickup`, `Order.IsRetail`
- [x] BE `Ordering.Application` + `Ordering.Infrastructure`: `MarketAcceptMinutes` (120 min), `ConfirmPickup`, `GetSellerOrderMetrics`, `ReturnUseCases`, auto-aprovação (48 h) e auto-reembolso (7 dias) no `ProcessOrderTimeoutsHandler`, migração `AddReturnsAndMetrics`, endpoints `/seller/orders/*`, `/me/orders/{id}/return`, `/me/returns/*`, `/seller/returns/*` e `/returns/{id}/photos/{photoId}`
- [x] BE testes de integração (`ReturnsAndAcceptTimeoutTests` `CA_MKT_03..04` e `CA_MKT2_05..08`) + `SellerIsolationTests` + `ArchitectureTests`
- [x] FE regenerar `@mawi-market/api-client`, strings `pt-BR` em `@mawi-market/i18n`, fluxo de devolução em `apps/web/src/app/pedidos/[id]/page.tsx`, indicador de cancelamento + confirmação de retirada em `OrdersTab.tsx` e aba `Devoluções` (`ReturnsTab.tsx`) no Portal
- [x] QA Playwright E2E fluxo 7 (`devolucao-arrependimento.spec.ts`) + `dotnet test` (155/155 integração, 43/43 arquitetura) + `turbo run lint typecheck test` (39/39)
- [x] DOCS fechar `SPEC-MKT-002`, `docs/specs/README.md` e `docs/90-roadmap-checklists.md` (`F3-BE-02`)

## 9. Decisões aprovadas (dono do produto)
1. **Prazo padrão de aceite em Lojas (`RN-MKT-05`)**: aprovado — **2 horas (120 min)** configurável em `OrderingOptions.MarketAcceptMinutes`, contado a partir da confirmação do pagamento.
2. **Janelas de devolução**: aprovado — **7 dias corridos** com aprovação automática para arrependimento (CDC art. 49) e **30 dias corridos** no autoatendimento para defeito/item errado (casos mais antigos via suporte).
3. **Confirmação de retirada `pickup` no Portal**: aprovado — `POST /api/v1/seller/orders/{id}/pickup-confirm` validando o código de 4 dígitos do consumidor (`Ready → Delivered`).

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial para aprovação do dono do produto | Antigravity |
| 2026-12-15 | 1.0 | Implementação completa (`RestockAsync`, `ReturnRequest`, `ConfirmPickup`, `GetSellerOrderMetrics`, `MarketAcceptMinutes`, migration `AddReturnsAndMetrics`, `@mawi-market/api-client`, fluxo em `/pedidos/[id]` e aba `Devoluções` no Portal, `ReturnsAndAcceptTimeoutTests` e E2E fluxo 7 `devolucao-arrependimento.spec.ts`) | Antigravity |
