# SPEC-MKT-001 — Carrinho com várias lojas, pagamento único com split e recusa parcial

Status: **Aprovada · implementada (v1.0)** (dono do produto, 2026-12-15)
Módulo: `ordering`, `payments` (com tela de acompanhamento `/checkouts/[id]` no `web`) · Fase: F3 (Bloco B — Etapa 12, `F3-BE-01`) · Autor: Antigravity · Data: 2026-12-15
Specs relacionadas: [SPEC-CAT-002](SPEC-CAT-002-catalogo-varejo.md), [SPEC-ORD-001](SPEC-ORD-001-pedido-delivery.md), [SPEC-PAY-001](SPEC-PAY-001-pagamentos.md), [SPEC-FIN-001](SPEC-FIN-001-financeiro-da-loja.md), [docs/31 §3–4](../31-marketplace-lojas.md), [docs/60 §2](../60-testes-qualidade.md) (E2E fluxo 6)

## 1. Contexto e problema
Na Entrega (F2), o carrinho aceita itens de **uma loja por vez** (`RN-ORD-01`). No marketplace de **Lojas (F3)**, o consumidor frequentemente compra produtos de **duas ou mais lojas locais** numa mesma compra (ex.: um ventilador no Bazar Central e uma camiseta na Loja de Moda), esperando:
- Um único carrinho agrupado por loja, escolhendo **entrega ou retirada** separadamente para cada loja;
- **Um único pagamento** (1 Pix ou 1 cobrança no cartão) somando todas as lojas;
- **Subpedidos independentes por loja**, com split de pagamento e frete por loja;
- **Recusa parcial limpa (`RN-MKT-04`)**: se a Loja A recusar seu subpedido e a Loja B aceitar o dela, apenas a parte da Loja A é estornada ao consumidor e seu estoque é devolvido, enquanto o pedido e o repasse da Loja B seguem intactos.

Atores envolvidos (`docs/01`):
- **A01 (Consumidor)**: monta carrinho multi-loja, escolhe entrega/retirada por loja, paga uma vez e acompanha cada subpedido no pedido-pai (`Checkout`).
- **A03/A04/A05 (Equipe de cada loja)**: recebe e gerencia apenas o seu próprio subpedido no Portal do Parceiro / MAWI Parceiro, sem nunca enxergar as outras lojas do mesmo checkout.

Regulatório (`docs/03`): estorno parcial proporcional de comissão e repasse no PSP (`RN-PAY-03`), sem retenção indevida ao consumidor quando uma loja recusa.

## 2. Histórias de usuário
- Como **consumidor**, quero colocar produtos de várias lojas no mesmo carrinho, escolher entrega ou retirada para cada loja e pagar tudo de uma só vez, para comprar rápido na minha cidade.
- Como **consumidor**, quero que, se uma das lojas recusar meu pedido, apenas o valor daquela loja seja estornado automaticamente e as outras entregas continuem normalmente.
- Como **lojista**, quero ver e aceitar/recusar apenas os itens da minha loja (com meu número de pedido, meu frete e meu extrato financeiro), independentemente de o cliente ter comprado em outras lojas juntas.

## 3. Regras de negócio
- **RN-MKT1-01 (Carrinho multi-loja dedicado para Lojas)**: o carrinho de Lojas (`MarketCart`, `/api/v1/me/market/cart`) aceita linhas de produtos de varejo (`Product` + `ProductVariant`) de **até 10 lojas simultâneas** (máximo de 50 linhas no total), agrupadas por `sellerId`. Cada loja do carrinho tem modo de atendimento independente: `delivery` (padrão) ou `pickup` (retirada na loja, frete `R$ 0,00`). O carrinho da Entrega (`/api/v1/me/cart`, `RN-ORD-01`) continua de loja única sem alterações.
- **RN-MKT1-02 (Cotação por grupo de loja)**: `POST /api/v1/me/market/checkout/quote` valida cada grupo de loja separadamente (loja visível e aberta, estoque disponível de todas as variações, idade mínima se aplicável, pedido mínimo da loja e área de entrega para grupos em `delivery`), devolvendo subtotal, frete, desconto (`0` na F3), total e eventuais problemas por loja. Se todos os grupos forem `pickup`, `addressId` é opcional; se houver pelo menos um grupo `delivery`, `addressId` é obrigatório.
- **RN-MKT1-03 (Pedido-pai `Checkout` e subpedidos `Order`)**: `POST /api/v1/me/checkouts` (com `Idempotency-Key`) cria um **pedido-pai `Checkout`** (`ordering.checkouts`) e **1 subpedido `Order` por loja**, cada um com `CheckoutId`, `FulfillmentMode` (`delivery` | `pickup`), seu número diário próprio na loja e seu frete. As reservas de estoque de todas as lojas são feitas antes de persistir; se qualquer loja falhar por falta de estoque (`catalog.out_of_stock`) ou erro de gravação, todas as reservas já realizadas para o `Checkout` são imediatamente liberadas (atomicidade).
- **RN-MKT1-04 (Pagamento único com split por loja)**: o checkout multi-loja usa pagamento **online único** (`pix` ou `card`) em `POST /api/v1/me/checkouts/{checkoutId}/payment` (com `Idempotency-Key`). No módulo `payments`:
  - É criada **1 cobrança única (`CheckoutCharge`)** pelo valor total somado das N lojas, enviando ao `IPaymentGateway` a lista de splits por loja (`IReadOnlyList<SellerSplitPart>`), gerando 1 único Pix copia-e-cola ou 1 única captura de cartão;
  - Em paralelo, são criados **N registros `Payment`** (1 por subpedido/loja, com `CheckoutId` e o mesmo `ProviderPaymentId`), mantendo 100% de compatibilidade com `finance`, `support`, repasses e conciliação;
  - Ao confirmar a cobrança única no PSP (webhook verificado ou `dev/pay`), todos os N `Payment`s são capturados, cada loja recebe seu `PaymentConfirmedIntegrationEvent` (alimentando seu extrato no `finance`), todos os N subpedidos vão para `awaiting_acceptance` com baixa definitiva de estoque (`CommitAsync`) e cada loja é notificada apenas do seu subpedido (`CA-MKT-01`).
- **RN-MKT1-05 (`RN-MKT-04` — Recusa ou cancelamento parcial)**: após confirmado o pagamento, cada subpedido `Order` tem ciclo independente. Se a Loja A recusar ou cancelar o subpedido A (ou o consumidor cancelar apenas o subpedido A antes do aceite):
  - `IOrderSettlement.RefundAsync(orderA.Id, orderA.TotalCents, reason)` estorna **somente** o `Payment` da Loja A (enviando estorno parcial no mesmo `ProviderPaymentId` com o split da Loja A), atualiza `CheckoutCharge.RefundedCents` e emite `RefundCompletedIntegrationEvent` apenas para a Loja A;
  - `IInventoryService.ReleaseAsync(orderA.Id)` devolve o estoque da Loja A;
  - Os demais subpedidos (ex.: Loja B) e seus pagamentos/extratos permanecem intactos (`CA-MKT-02`).
- **RN-MKT1-06 (Expiração de pagamento único)**: se o Pix do `Checkout` vencer (15 min) ou o timeout de não pago (20 min) ocorrer antes da confirmação, a cobrança é marcada `expired`, **todos os subpedidos do `Checkout`** são cancelados e **todas as reservas de estoque** de todas as lojas são liberadas.
- **RN-MKT1-07 (`RN-MKT-06` — Preparação para benefícios por grupo)**: cada grupo no carrinho e no `Checkout` expõe `FulfillmentMode`, `SubtotalCents`, `DeliveryFeeCents`, `DiscountCents` (`0` até a F6) e `TotalCents`, garantindo que frete grátis, cupons e cashback da F6 se apliquem por grupo de loja.
- **RN-MKT1-08 (Isolamento entre lojas)**: cada loja só enxerga, recebe eventos SignalR/push e atua sobre o seu próprio `Order` (`X-Seller-Id`). Nenhuma rota de vendedor expõe subpedidos ou totais de outras lojas do mesmo `Checkout`.

## 4. Critérios de aceite (viram testes)
- **CA-MKT-01**: **Dado** um carrinho multi-loja com produtos de 2 lojas (Loja A e Loja B), **quando** o consumidor fecha o checkout e o pagamento único (Pix ou cartão) é confirmado, **então** existem 2 subpedidos (`Order A` e `Order B`) vinculados ao mesmo `Checkout`, cada loja vê somente o seu subpedido, cada loja recebe notificação de pedido novo, o estoque de ambas é confirmado e o `finance` de cada loja registra apenas o valor do seu subpedido.
- **CA-MKT-02**: **Dado** um `Checkout` pago com 2 lojas (Loja A e Loja B), **quando** a Loja A recusa o seu subpedido e a Loja B aceita o dela, **então** apenas o valor da Loja A é estornado ao consumidor (estorno parcial na cobrança única revertendo só o split da Loja A), o estoque da Loja A volta ao disponível, o `finance` da Loja A registra o estorno e o subpedido + pagamento da Loja B seguem aceitos/capturados intactos.
- **CA-MKT1-03 (Entrega vs retirada por loja)**: **Dado** um carrinho com Loja A em `delivery` (frete R$ 6,00) e Loja B em `pickup` (frete R$ 0,00), **quando** cotado e fechado, **então** o subpedido A cobra R$ 6,00 de frete e o subpedido B cobra R$ 0,00 com `fulfillmentMode = "pickup"` e código de retirada de 4 dígitos.
- **CA-MKT1-04 (Atomicidade de reserva entre lojas)**: **Dado** um carrinho com Loja A (estoque ok) e Loja B (sem estoque suficiente ao fechar), **quando** o checkout é enviado, **então** a API retorna `409 Conflict` (`catalog.out_of_stock`), nenhum subpedido é gravado e o estoque da Loja A não fica preso em reserva órfã.
- **CA-MKT1-05 (Expiração de pagamento único)**: **Dado** um `Checkout` Pix com reservas nas Lojas A e B, **quando** o Pix vence, **então** ambos os subpedidos são cancelados e as reservas de estoque das 2 lojas são liberadas.
- **CA-MKT1-06 (Isolamento multi-loja)**: **Dado** um `Checkout` com Lojas A e B, **quando** a Loja A tenta acessar ou alterar o subpedido da Loja B (ou seu pagamento), **então** recebe `404 Not Found` / `403 Forbidden`; `SellerIsolationTests` permanece verde.

## 5. Fora do escopo
- Prazo de aceite estendido de varejo (2 h em horário comercial), devolução e arrependimento em 7 dias (Etapa 13 — `SPEC-MKT-002`).
- Cupons da loja/MAWI, frete grátis e cashback do clube MAWI+ (Bloco E — F6).
- Entrega pela rede MAWI de entregadores (Bloco D — F5).
- Aba Lojas completa no app mobile e páginas de produto com SEO `Product` no site (Etapa 17 — Telas de Lojas).

## 6. Plano técnico
### 6.1 Domínio
**`Ordering.Domain`**:
- Novo enum `FulfillmentMode { Delivery = 0, Pickup = 1 }`.
- Novo record `MarketCartLine(Guid Id, Guid SellerId, Guid ProductId, Guid VariantId, string Name, string? VariantName, int Quantity, string? Notes)`.
- Novo agregado `MarketCart : AggregateRoot<Guid>` (`Id = CustomerId`): `Lines` (`List<MarketCartLine>`), `Fulfillments` (`Dictionary<Guid, FulfillmentMode>`). Limites: até 10 lojas, até 50 linhas, quantidade 1–50. Métodos `Put`, `Remove`, `SetFulfillment(Guid sellerId, FulfillmentMode mode)`, `Clear`.
- Novo agregado `Checkout : AggregateRoot<Guid>` (pedido-pai do consumidor, `CustomerId`): `OrderIds` (`List<Guid>`), `PaymentMethod`, `SubtotalCents`, `DeliveryFeeCents`, `DiscountCents`, `TotalCents`, `CreatedAt`.
- Em `Order` (aditivo, retrocompatível):
  - `Guid? CheckoutId { get; private set; }` (nulo em pedidos avulsos da F2)
  - `FulfillmentMode FulfillmentMode { get; private set; }` (padrão `Delivery`)
  - Em `PlaceOrderData`: parâmetros opcionais no final (`Guid? CheckoutId = null, FulfillmentMode FulfillmentMode = FulfillmentMode.Delivery`).

**`Payments.Domain`**:
- Novo agregado `CheckoutCharge : AggregateRoot<Guid>` (cobrança única do pedido-pai, pertence ao `CustomerId`): `CheckoutId`, `CustomerId`, `Method` (`pix` | `card`), `TotalAmountCents`, `Status` (`PaymentStatus`), `Provider`, `ProviderPaymentId`, `PixCode`, `ExpiresAt`, `CreatedAt`, `ConfirmedAt`, `FailureReason`, `RefundedCents`.
- Em `Payment` (aditivo, retrocompatível): `Guid? CheckoutId { get; private set; }`.

### 6.2 Aplicação
**`Ordering.Contracts`**:
- Estender `OrderForPayment` / `IOrderPayments`:
  - Novo record `CheckoutForPayment(Guid CheckoutId, Guid CustomerId, string PaymentMethod, long TotalCents, IReadOnlyList<OrderForPayment> Orders)`.
  - `IOrderPayments.GetCheckoutAsync(Guid checkoutId, CancellationToken ct)`
  - `IOrderPayments.MarkCheckoutPaidAsync(Guid checkoutId, CancellationToken ct)`
  - `IOrderPayments.CancelUnpaidCheckoutAsync(Guid checkoutId, string reason, CancellationToken ct)`

**`Ordering.Application`**:
- `GetMarketCartQuery`, `PutMarketCartLineCommand`, `RemoveMarketCartLineCommand`, `SetMarketCartFulfillmentCommand`, `ClearMarketCartCommand`.
- `QuoteMarketCheckoutQuery(Guid? AddressId)` → `MarketCheckoutQuoteDto` com grupos por loja (`MarketCartGroupQuoteDto`).
- `PlaceMarketCheckoutCommand(Guid? AddressId, string PaymentMethod, string? Notes)` → `PlacedCheckoutDto(CheckoutId, TotalCents, Orders[])`.
  - Valida todas as lojas (abertas, online habilitado, áreas de entrega para `delivery`, estoque disponível).
  - Reserva estoque loja por loja; em qualquer falha, libera todas as reservas já criadas (rollback completo).
  - Cria `Checkout` + N `Order`s (gravando com o escopo de cada loja ou em lote controlado), limpa `MarketCart` e publica `OrderPlacedIntegrationEvent` para cada subpedido.
- `ListMyCheckoutsQuery`, `GetMyCheckoutQuery(Guid CheckoutId)` → `CheckoutDetailDto` (pedido-pai + lista de subpedidos com status, valores, frete, modo de entrega/retirada e resumo do pagamento/estorno).

**`Payments.Application`**:
- Estender `IPaymentGateway` com sobrecargas/métodos multi-split:
  - `SellerSplitPart(Guid SellerId, long SellerCents, long CommissionCents)`
  - `CreateMultiPixAsync(Guid chargeId, long totalAmountCents, IReadOnlyList<SellerSplitPart> splits, DateTimeOffset expiresAt, CancellationToken ct)`
  - `ChargeMultiCardAsync(Guid chargeId, string cardToken, long totalAmountCents, IReadOnlyList<SellerSplitPart> splits, CancellationToken ct)`
  - Implementado no `SimulatedPaymentGateway` (e pronto para o PSP real do ADR-005).
- `StartCheckoutPaymentCommand(Guid CheckoutId, string? CardToken)` → cria `CheckoutCharge` + N `Payment`s vinculados (`CheckoutId` + mesmo `ProviderPaymentId`), confirma na hora se cartão aprovado ou devolve Pix único.
- `GetCheckoutPaymentQuery(Guid CheckoutId)` → `CheckoutPaymentDto` (status da cobrança única, Pix, total pago, total estornado, detalhamento por subpedido).
- `Confirmation.SyncCheckoutAsync(CheckoutCharge charge)` — chamado pelo webhook/dev-pay quando o `ProviderPaymentId` pertence a uma `CheckoutCharge`: captura todos os N `Payment`s, publica `PaymentConfirmedIntegrationEvent` por loja e chama `IOrderPayments.MarkCheckoutPaidAsync`. Se `Expired`, marca todos os `Payment`s expirados e chama `CancelUnpaidCheckoutAsync`.
- `Refunds.RefundAsync(Payment payment, ...)` — quando `payment.CheckoutId` não é nulo, também incrementa `CheckoutCharge.RefundedCents` e atualiza o status da `CheckoutCharge` (`PartiallyRefunded` / `Refunded`).
- `DevPayCheckout` (ou o próprio `POST /api/v1/dev/payments/{id}/pay` reconhece tanto `Payment.Id` quanto `CheckoutCharge.Id`!).

### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| `GET` | `/api/v1/me/market/cart` | consumidor | `ordering` | sim | `200 MarketCartDto` |
| `PUT` | `/api/v1/me/market/cart/lines` | consumidor | `ordering` | sim | `200 MarketCartDto` / `400` / `409` |
| `DELETE` | `/api/v1/me/market/cart/lines/{lineId}` | consumidor | `ordering` | sim | `200 MarketCartDto` |
| `PUT` | `/api/v1/me/market/cart/stores/{sellerId}/fulfillment` | consumidor | `ordering` | sim | `200 MarketCartDto` |
| `DELETE` | `/api/v1/me/market/cart` | consumidor | `ordering` | sim | `204` |
| `POST` | `/api/v1/me/market/checkout/quote` | consumidor | `ordering` | sim | `200 MarketCheckoutQuoteDto` |
| `POST` | `/api/v1/me/checkouts` (`Idempotency-Key`) | consumidor | `ordering` | sim | `201 PlacedCheckoutDto` / `400` / `409` |
| `GET` | `/api/v1/me/checkouts` e `/api/v1/me/checkouts/{id}` | consumidor | `ordering` | sim | `200 CheckoutDetailDto` / `404` |
| `POST` | `/api/v1/me/checkouts/{id}/payment` (`Idempotency-Key`) | consumidor | `payments` | sim | `201 CheckoutPaymentDto` / `400` / `409` |
| `GET` | `/api/v1/me/checkouts/{id}/payment` | consumidor | `payments` | sim | `200 CheckoutPaymentDto` / `404` |

Rotas de vendedor (`/api/v1/seller/orders/*`) e de estorno/financeiro não mudam de URL: cada loja continua vendo seu próprio subpedido `Order` e seu próprio extrato!

### 6.4 Banco
Migração aditiva no schema `ordering` (`AddMultiStoreCheckout`):
- `ordering.market_carts`: `id` (PK = `customer_id`), `lines` (jsonb), `fulfillments` (jsonb).
- `ordering.checkouts`: `id` (PK), `customer_id`, `order_ids` (jsonb), `payment_method` (30), `subtotal_cents`, `delivery_fee_cents`, `discount_cents`, `total_cents`, `created_at`. Índice: `(customer_id, created_at)`.
- `ordering.orders`: colunas aditivas `checkout_id` (`uuid`, nullable, índice `ix_orders_checkout_id`) e `fulfillment_mode` (`varchar(20)`, default `'Delivery'`).

Migração aditiva no schema `payments` (`AddCheckoutCharges`):
- `payments.checkout_charges`: `id` (PK), `checkout_id` (unique), `customer_id`, `method` (20), `total_amount_cents`, `refunded_cents`, `status` (30), `provider` (30), `provider_payment_id` (100, índice), `pix_code` (500), `expires_at`, `created_at`, `confirmed_at`, `failure_reason` (200).
- `payments.payments`: coluna aditiva `checkout_id` (`uuid`, nullable, índice `ix_payments_checkout_id`).

### 6.5 Integrações e eventos
- Reutiliza `OrderPlacedIntegrationEvent`, `OrderStatusChangedIntegrationEvent`, `PaymentConfirmedIntegrationEvent` e `RefundCompletedIntegrationEvent` — um por subpedido/loja, garantindo que **Tempo Real (SignalR)**, **Notificações**, **Financeiro (`finance`)** e **Suporte (`support`)** funcionem automaticamente sem alterações estruturais.
- Reutiliza `IInventoryService` (`SPEC-CAT-002`) para reserva/confirmação/liberação por subpedido.

### 6.6 Frontend
Todas as strings em `packages/i18n/src/pt-BR.ts`, cores via `@mawi-market/tokens`:
- **Site (`apps/web`)**:
  - Página `/sacola-lojas` (ou aba/rota dedicada do carrinho multi-loja): exibe itens agrupados por loja com seletor **Entrega / Retirada na loja** por grupo, frete individual, endereço e botão "Fechar compra" → redireciona para `/checkouts/[id]`.
  - Página `/checkouts/[id]`: exibe o pagamento único (Pix copia-e-cola + `Simular pagamento` em dev, ou Cartão), resumo financeiro (`Pago` / `Estornado parcialmente`) e lista dos subpedidos por loja com status ao vivo (`useRealtime`) e link para cada `/pedidos/[orderId]`.
- **Portal do Parceiro (`apps/partner-web`)**:
  - `OrdersTab` exibe selo "Retirada na loja" quando `fulfillmentMode === 'pickup'` (e continua funcionando igualmente para aceitar/recusar cada subpedido!).
- A aba completa "Lojas" no app mobile e a página de produto com SEO `Product` no site entram na Etapa 17.

### 6.7 Segurança e LGPD
- Todas as rotas `/me/market/*` e `/me/checkouts/*` verificam `CustomerId == user.UserId`; consumidor A nunca lê nem paga `Checkout` do consumidor B.
- Isolamento entre lojas garantido pelo filtro global `IOwnedBySeller` em `Order` e `Payment` (`CA-MKT1-06`).
- `Idempotency-Key` obrigatório em `POST /me/checkouts` e `POST /me/checkouts/{id}/payment`.

### 6.8 Observabilidade
- Logs estruturados na criação de `Checkout` (`checkoutId`, `storeCount`, `totalCents`), confirmação de `CheckoutCharge` e estorno parcial por recusa de loja (`checkoutId`, `orderId`, `sellerId`, `refundAmountCents`).

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| RN-MKT1-01/04 | Unidade (`Ordering.UnitTests` / `Payments.UnitTests`) | `MarketCart` (limites, modos por loja) e cálculo de split/estorno parcial em `CheckoutCharge` |
| CA-MKT-01 | Integração (`MultiStoreCheckoutTests`) | `CA_MKT_01_Carrinho_com_2_lojas_gera_2_pedidos_isolados_com_notificacao_e_financeiro` |
| CA-MKT-02 | Integração (`MultiStoreCheckoutTests`) | `CA_MKT_02_Recusa_da_loja_A_estorna_apenas_sua_parte_e_mantem_loja_B_intacta` |
| CA-MKT1-03 | Integração (`MultiStoreCheckoutTests`) | `CA_MKT1_03_Entrega_e_retirada_por_loja_calculam_frete_independente` |
| CA-MKT1-04 | Integração (`MultiStoreCheckoutTests`) | `CA_MKT1_04_Falta_de_estoque_na_segunda_loja_faz_rollback_da_reserva_da_primeira` |
| CA-MKT1-05 | Integração (`MultiStoreCheckoutTests`) | `CA_MKT1_05_Expiracao_do_Pix_unico_cancela_todos_subpedidos_e_libera_estoques` |
| CA-MKT1-06 | Integração (`MultiStoreCheckoutTests` + `SellerIsolationTests`) | `CA_MKT1_06_Isolamento_entre_lojas_e_consumidores_no_mesmo_checkout` |
| E2E fluxo 6 (`docs/60 §2`) | E2E Playwright | `e2e/tests/carrinho-multiloja.spec.ts` (carrinho com 2 lojas → Pix único → loja A recusa e loja B aceita no Portal → consumidor vê estorno parcial em `/checkouts/[id]`) |

## 8. Tarefas
- [x] BE `Ordering.Domain` + `Ordering.Contracts`: `MarketCart`, `Checkout`, `FulfillmentMode`, `Order.CheckoutId`, `IOrderPayments` multi-loja
- [x] BE `Payments.Domain` + `Payments.Application` + `Payments.Infrastructure`: `CheckoutCharge`, `Payment.CheckoutId`, multi-split no `IPaymentGateway`/`SimulatedGateway`, confirmação única, estorno parcial refletido na `CheckoutCharge`, migração `AddCheckoutCharges` e endpoints `/me/checkouts/{id}/payment`
- [x] BE `Ordering.Application` + `Ordering.Infrastructure`: casos de uso de `MarketCart` e `Checkout` (com reserva/rollback atômico de estoque entre lojas), migração `AddMultiStoreCheckout` e endpoints `/me/market/*` e `/me/checkouts/*`
- [x] BE `DemoData`: produto de varejo semeado também na `Pizzaria Forno da Praça` (Marina) além do `Bazar Central` (José) para o E2E fluxo 6
- [x] BE testes de integração `CA_MKT_01..02` e `CA_MKT1_03..06` (`MultiStoreCheckoutTests`) + `SellerIsolationTests` + `ArchitectureTests`
- [x] FE regenerar `@mawi-market/api-client`, adicionar chaves `pt-BR` em `@mawi-market/i18n`, criar `/sacola-lojas` e `/checkouts/[id]` no `apps/web`, indicador na barra de navegação e selo "Retirada na loja" no `OrdersTab` do Portal
- [x] QA Playwright E2E fluxo 6 (`carrinho-multiloja.spec.ts`) + `dotnet test` (149/149 integração, 43/43 arquitetura) + `turbo run lint typecheck test` (39/39)
- [x] DOCS fechar `SPEC-MKT-001`, `docs/specs/README.md` e `docs/90-roadmap-checklists.md` (`F3-BE-01`)

## 9. Decisões aprovadas (dono do produto)
1. **Carrinho separado para Lojas (`/me/market/cart`)**: aprovado — `/me/cart` permanece exclusivo para Entrega (1 restaurante por vez) e `/me/market/cart` + `/me/checkouts` atendem Lojas com várias lojas agrupadas.
2. **Pagamento somente online em checkout multi-loja**: aprovado — apenas **Pix** ou **cartão**.
3. **Retirada na loja (`pickup`)**: aprovado — frete `R$ 0,00`, `addressId` opcional quando todas as lojas do carrinho forem `pickup` e código de retirada de 4 dígitos gerado em todo subpedido `pickup`.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial para aprovação do dono do produto | Antigravity |
| 2026-12-15 | 1.0 | Implementação completa (backend `ordering`/`payments` com migrations, `@mawi-market/api-client`, `/sacola-lojas`, `/checkouts/[id]`, selo de retirada no Portal, `MultiStoreCheckoutTests` e E2E fluxo 6 `carrinho-multiloja.spec.ts`) | Antigravity |
