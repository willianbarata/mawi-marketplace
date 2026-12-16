# SPEC-PRT-001 — API de Parceiros: aplicações, OAuth por loja, escopos e webhooks assinados

Status: **Aprovada · implementada (v1.0)** (dono do produto, 2026-12-15)
Módulo: `partners` (com contratos aditivos em `catalog`, `ordering`, `sellers`, `finance`, `delivery`; telas no `backoffice` e `partner-web`) · Fase: F3 (Bloco B — Etapa 15, `F3-BE-04`) · Autor: Antigravity · Data: 2026-12-15
Specs relacionadas: [docs/12-integracao-mawi-gestao.md](../12-integracao-mawi-gestao.md), [ADR-001](../adr/ADR-001-separacao-do-mawi-gestao.md), [SPEC-CAT-002](SPEC-CAT-002-catalogo-varejo.md), [SPEC-MKT-001](SPEC-MKT-001-carrinho-multiloja-e-recusa-parcial.md), [SPEC-MKT-002](SPEC-MKT-002-devolucao-e-arrependimento.md), [SPEC-FIN-001](SPEC-FIN-001-financeiro-da-loja.md), [SPEC-AUD-001](SPEC-AUD-001-auditoria-e-registros-de-acesso.md)

## 1. Contexto e problema
O marketplace já opera de forma independente pelo Portal do Parceiro, mas lojistas que usam um sistema de gestão (ERP/PDV — sendo o **MAWI Gestão** o primeiro integrador) não querem redigitar catálogo, preços e estoque nem gerenciar pedidos em duas telas (`docs/12 §1`).

Pelo [ADR-001](../adr/ADR-001-separacao-do-mawi-gestao.md), **não existe atalho privado** nem referência de projeto entre o marketplace e o MAWI Gestão. Toda integração acontece via **API de Parceiros** versionada (`/api/v1/partners/...`), com autenticação OAuth 2.0 (Authorization Code + PKCE) por loja, escopos granulares, idempotência obrigatória em escrita e webhooks assinados com HMAC-SHA256.

Atores envolvidos (`docs/01`):
- **A07 (Operação MAWI)**: cadastra, gerencia, suspende e rotaciona segredos de aplicações parceiras no Backoffice (`partners.manage`).
- **A03 (Lojista — dono/gerente)**: autoriza uma aplicação parceira via tela de consentimento OAuth no Portal do Parceiro, acompanha entregas de webhooks, aciona reenvios e pode desvincular a integração a qualquer momento.
- **Integrador externo (ERP/PDV — ex.: conector do MAWI Gestão)**: troca o código OAuth + PKCE por tokens por loja, sincroniza catálogo/estoque, recebe webhooks assinados de pedidos/entregas/devoluções e aceita/avança pedidos pela API.

## 2. Histórias de usuário
- **US-PRT-01 (Cadastro de aplicação)**: como **operação MAWI**, quero cadastrar aplicações parceiras no Backoffice (nome, URIs de redirecionamento, escopos permitidos e URL de webhook) recebendo `client_id`, `client_secret` e `webhook_secret` uma única vez, para habilitar integradores de forma segura e auditada.
- **US-PRT-02 (Vínculo OAuth + PKCE)**: como **lojista (dono/gerente)**, quero autorizar uma aplicação parceira vendo claramente os escopos solicitados e escolhendo qual loja vincular, para conectar meu ERP sem compartilhar minha senha.
- **US-PRT-03 (Sincronização de catálogo e estoque)**: como **integrador**, quero enviar produtos/variações e saldos de estoque pela API de Parceiros com idempotência, mantendo meu ERP como fonte única da verdade (`RN-INT-01`).
- **US-PRT-04 (Pedidos e webhooks assinados)**: como **integrador**, quero receber webhooks `order.created`, `order.status_changed`, `order.cancelled`, `delivery.*`, `return.requested` e `store.paused` assinados com HMAC-SHA256 e com reenvio automático por 24 h, e poder aceitar/recusar/avançar o pedido pela API.
- **US-PRT-05 (Continuidade e revogação)**: como **lojista**, quero receber alerta para aceitar manualmente no Portal caso o integrador fique fora do ar (`RN-INT-02`), e poder desvincular a aplicação revogando tokens e webhooks na hora sem perder meu catálogo (`RN-INT-03`).

## 3. Regras de negócio
- **RN-PRT-01 (Separação estrita — ADR-001)**: nenhum projeto do marketplace referencia o MAWI Gestão; o módulo `partners` é genérico e só referencia `*.Contracts` dos demais módulos (`ArchitectureTests`).
- **RN-PRT-02 (Segredos protegidos)**: `client_secret`, códigos de autorização, `access_token` e `refresh_token` nunca são armazenados em texto puro no banco — apenas hashes criptográficos (SHA-256 para tokens/códigos aleatórios de alta entropia; PBKDF2-SHA256 para `client_secret`). O `webhook_secret` é armazenado protegido (ou criptografado em repouso pela chave configurada) para permitir assinar entregas HMAC-SHA256 e pode ser rotacionado pelo Backoffice com janela de transição.
- **RN-PRT-03 (OAuth 2.0 Authorization Code + PKCE obrigatório)**:
  - Somente `owner` ou `manager` da loja (`ISellerDirectory.CanEditStoreAsync`) pode aprovar o consentimento.
  - `redirect_uri` deve corresponder exatamente a uma das URIs cadastradas na aplicação (HTTPS obrigatório fora de Development; `http://localhost` / `http://127.0.0.1` permitido em dev/testes).
  - PKCE com `code_challenge_method=S256` é obrigatório; o código de autorização vale por **5 minutos** e é de uso único (reutilização revoga os tokens já emitidos por ele).
  - Os escopos concedidos são a interseção dos escopos solicitados com os `AllowedScopes` da aplicação: `catalog:read`, `catalog:write`, `stock:write`, `orders:read`, `orders:write`, `store:write`, `finance:read`.
- **RN-PRT-04 (Isolamento absoluto por loja e por escopo)**: cada `access_token` pertence a exatamente uma `(ApplicationId, SellerId)` e carrega um conjunto imutável de escopos. O middleware/handler da API de Parceiros define `ISellerContextSetter.SetSeller(connection.SellerId)` (ignorando qualquer `X-Seller-Id` externo) e recusa com `403 partners.scope_required` qualquer chamada fora dos escopos concedidos.
- **RN-PRT-05 (Idempotência obrigatória em escrita e limites)**: todas as rotas de escrita em `/api/v1/partners/v1/*` (`POST`, `PUT`, `PATCH`) exigem o cabeçalho `Idempotency-Key` (escopado pela conexão da loja). Há limite de requisições por aplicação e por loja (`Partners:RateLimitPerAppPerMinute` padrão 600; `Partners:RateLimitPerStorePerMinute` padrão 120).
- **RN-PRT-06 (Webhooks assinados com anti-replay e recuo exponencial de 24 h)**:
  - Todo webhook envia `X-Mawi-Event`, `X-Mawi-Delivery` (UUID), `X-Mawi-Timestamp` (epoch em segundos) e `X-Mawi-Signature: t=<timestamp>,v1=<hex(HMAC-SHA256(secret, "<timestamp>.<rawBody>"))>`.
  - Em caso de falha (timeout de 10 s, erro de rede ou status fora de `2xx`), o sistema reenfileira com recuo exponencial ao longo de **24 horas** (tentativas em `+1m`, `+5m`, `+15m`, `+1h`, `+3h`, `+6h`, `+13h`; configurável em `PartnersOptions`). Após esgotar tentativas, marca como `failed` e permite reenvio manual no painel.
  - Proteção contra SSRF: fora de Development/Test, URLs de webhook que resolvam para endereços privados/loopback/link-local são recusadas.
- **RN-INT-01 (Catálogo somente leitura quando integrado — `docs/12 §3`)**: enquanto a loja tiver conexão ativa com escopo `catalog:write`, operações de criação/edição/exclusão de produtos de varejo e ajuste manual de estoque pelo Portal do Parceiro (`/api/v1/seller/products/*`) retornam `409 catalog.managed_by_partner` com o nome da aplicação integradora, garantindo fonte única da verdade. A leitura no Portal continua liberada.
- **RN-INT-02 (Fallback para o MAWI Parceiro se o integrador não aceitar — `docs/12 §3`)**: quando a loja tem conexão ativa com `orders:write`, o pedido recebido (`awaiting_acceptance`) dispara webhook `order.created`, mas **continua aceitável manualmente no Portal/MAWI Parceiro**. Se o integrador não aceitar dentro do prazo de alerta de fallback (configurável: padrão 4 min em delivery / 30 min em Lojas) ou se a primeira entrega do webhook `order.created` falhar, o pedido passa a exibir alerta explícito de fallback (`partnerFallback = true`) no Portal para que o lojista aceite manualmente e não perca a venda.
- **RN-INT-03 (Revogação imediata preservando catálogo — `docs/12 §3`)**: desvincular uma aplicação no Portal (ou revogar via OAuth) invalida todos os `access_token` e `refresh_token` daquela conexão **imediatamente**, cancela entregas de webhook pendentes, libera a edição do catálogo no Portal e **preserva integralmente** todos os produtos já publicados no marketplace.

## 4. Critérios de aceite (viram testes)
- **CA-PRT-01 (Cadastro de aplicação no Backoffice)**: **Dado** um operador com permissão `partners.manage`, **quando** cadastra uma aplicação com `redirectUris`, `allowedScopes` e `webhookUrl`, **então** recebe `clientId`, `clientSecret` e `webhookSecret` na resposta de criação, a listagem subsequente nunca expõe os segredos, e a ação fica registrada na trilha de auditoria.
- **CA-PRT-02 (OAuth 2.0 + PKCE `S256` ponta a ponta)**: **Dado** uma aplicação ativa e um dono/gerente autenticado, **quando** ele aprova o consentimento com `code_challenge` (`S256`) e o integrador troca o `code` enviando `code_verifier` válido (e depois renova via `refresh_token`), **então** recebe `access_token` vinculado àquela loja e escopos; um `code_verifier` inválido ou reuso do `code` falha com `400`.
- **CA-PRT-03 (Escopos, isolamento multi-loja e idempotência)**: **Dado** um token da Loja A com apenas `catalog:write`, **quando** o integrador chama `POST /api/v1/partners/v1/catalog/products/upsert` com `Idempotency-Key`, **então** cria/atualiza apenas na Loja A e repete a resposta na segunda chamada com a mesma chave; **quando** tenta acessar `GET /api/v1/partners/v1/orders` (sem `orders:read`), recebe `403 partners.scope_required`; **quando** tenta ler pedido da Loja B mesmo tendo `orders:read`, recebe `404` (isolamento).
- **CA-PRT-04 (Catálogo somente leitura — `RN-INT-01`)**: **Dado** uma loja com integração ativa contendo `catalog:write`, **quando** um membro tenta criar/editar um produto de varejo ou ajustar estoque pelo Portal (`/api/v1/seller/products/*`), **então** recebe `409 catalog.managed_by_partner`; **quando** o integrador envia o mesmo produto/estoque via API de Parceiros, a atualização tem sucesso e reflete na vitrine e na busca.
- **CA-PRT-05 (Webhooks HMAC-SHA256, reenvio exponencial e painel)**: **Dado** uma loja integrada com `orders:read` e `webhookUrl` configurada, **quando** um pedido é pago e entra em `awaiting_acceptance`, **então** um webhook `order.created` é enviado com cabeçalhos `X-Mawi-Timestamp` e `X-Mawi-Signature` válidos; se o receptor retornar `500`, a entrega é agendada com recuo exponencial, aparece no painel de entregas do Portal e entrega com sucesso quando o receptor volta a responder `200`.
- **CA-PRT-06 (Fallback de aceite no Portal — `RN-INT-02`)**: **Dado** uma loja integrada com `orders:write` cujo webhook `order.created` falhou (ou cujo pedido passou do prazo de alerta sem aceite do integrador), **quando** o lojista lista os pedidos no Portal, **então** o pedido aparece sinalizado com `partnerFallback = true` e pode ser aceito manualmente pelo Portal sem perder a venda.
- **CA-PRT-07 (Revogação imediata preservando catálogo — `RN-INT-03`)**: **Dado** uma loja integrada com produtos sincronizados e tokens ativos, **quando** o dono desvincula a aplicação no Portal, **então** chamadas imediatas com `access_token` ou `refresh_token` retornam `401`, webhooks pendentes são cancelados, o catálogo permanece publicado no marketplace e volta a ser editável no Portal.
- **CA-PRT-08 (Fluxo E2E completo de cliente parceiro)**: cliente de teste em `e2e/tests/api-parceiros.spec.ts` (com receptor HTTP local) vincula via OAuth PKCE no Portal, envia produto pelo endpoint de catálogo, dispara uma compra de consumidor, recebe e valida a assinatura HMAC-SHA256 do webhook `order.created`, aceita o pedido pela API de Parceiros e desvincula a integração ao final.

## 5. Fora do escopo
- Conector no repositório do MAWI Gestão (`F3-BE-05`, Etapa 16 — apenas contrato `SPEC-INT-001`, sem alterar código fora deste repo).
- Portal de autoatendimento público para desenvolvedores terceiros se cadastrarem sozinhos e planos/quotas comerciais (`SPEC-PRT-002`, F9-BE-03).
- Sincronização de cardápio com complementos/meio-a-meio via API de Parceiros (nesta etapa o `catalog:write` cobre produtos de varejo com variações/SKU; cardápio pode ser estendido em `SPEC-PRT-002`).

## 6. Plano técnico

### 6.1 Domínio (`Mawi.Market.Modules.Partners.Domain`)
Agregados e entidades no schema `partners`:
- `PartnerApplication`: `Id`, `Name`, `Slug` (único), `Description`, `ClientId` (único, formato `mawi_app_...`), `ClientSecretHash`, `RedirectUris` (jsonb `List<string>`), `AllowedScopes` (jsonb `List<string>`), `WebhookUrl`, `WebhookSecret`, `PreviousWebhookSecret`, `PreviousWebhookSecretExpiresAt`, `Active`, `CreatedAt`, `UpdatedAt`.
- `StoreConnection` (`IOwnedBySeller`): `Id`, `ApplicationId`, `SellerId`, `GrantedScopes` (jsonb `List<string>`), `AuthorizedByAccountId`, `Status` (`Active`, `Revoked`), `ConnectedAt`, `RevokedAt`, `RevokedByAccountId`. Índice único parcial em `(ApplicationId, SellerId)` onde `Status = Active`.
- `OAuthAuthorizationCode`: `Id`, `ApplicationId`, `SellerId`, `AccountId`, `CodeHash` (único), `RedirectUri`, `Scopes` (jsonb), `CodeChallenge`, `CodeChallengeMethod` (`S256`), `ExpiresAt`, `UsedAt`, `CreatedAt`.
- `PartnerToken` (`IOwnedBySeller`): `Id`, `ConnectionId`, `ApplicationId`, `SellerId`, `AccessTokenHash` (único), `RefreshTokenHash` (único), `Scopes` (jsonb), `AccessExpiresAt`, `RefreshExpiresAt`, `RevokedAt`, `CreatedAt`.
- `WebhookDelivery` (`IOwnedBySeller`): `Id`, `ConnectionId`, `ApplicationId`, `SellerId`, `EventType`, `EventId`, `TargetUrl`, `PayloadJson`, `Status` (`Pending`, `Delivered`, `Failed`, `Cancelled`), `AttemptCount`, `MaxAttempts` (padrão 8), `NextAttemptAt`, `LastHttpStatus`, `LastError`, `CreatedAt`, `DeliveredAt`, `ExpiresAt` (`CreatedAt + 24h`).
- `WebhookDeliveryAttempt`: `Id`, `DeliveryId`, `AttemptNumber`, `AttemptedAt`, `HttpStatus`, `DurationMs`, `ResponseSnippet`, `ErrorMessage`, `Succeeded`.
- Value objects / utilitários puros de domínio: `PartnerScopes` (validação contra a lista oficial), `PkceVerifier` (`VerifyS256(verifier, challenge)`), `WebhookSigner` (`Sign(secret, timestamp, payload)` e `Verify(...)`), `WebhookBackoff` (cálculo do próximo instante de tentativa dentro de 24 h).

### 6.2 Contratos aditivos (respeitando `ArchitectureTests`)
- **`Partners.Contracts`**:
  - `PartnersModuleInfo` (`Code = "partners"`, `Schema = "partners"`).
  - `PartnersPermissions` (`Manage = "partners.manage"`).
  - `PartnerScopeNames` (`CatalogRead`, `CatalogWrite`, `StockWrite`, `OrdersRead`, `OrdersWrite`, `StoreWrite`, `FinanceRead`).
  - `IPartnerIntegrationGuard`:
    - `GetActiveCatalogManagerAsync(Guid sellerId, CancellationToken ct)` → retorna `ActivePartnerManager(Guid ApplicationId, string ApplicationName)?` se a loja tiver conexão ativa com `catalog:write` (`RN-INT-01`).
    - `HasActiveOrdersIntegrationAsync(Guid sellerId, CancellationToken ct)` e `HasFailedOrderWebhookAsync(Guid sellerId, Guid orderId, CancellationToken ct)` (`RN-INT-02`).
- **`Catalog.Contracts`**:
  - `ICatalogPartnerGateway`: `ListProductsAsync(Guid sellerId)`, `UpsertProductAsync(Guid sellerId, PartnerProductUpsertRequest)` e `UpdateStockBatchAsync(Guid sellerId, IReadOnlyList<PartnerStockUpdateItem>)` — reaproveitando validações de `Product`, categoria, licença, janela de promoção 30d e publicação de eventos (`ProductSearchChangedIntegrationEvent`, `ProductBackInStockIntegrationEvent`).
- **`Ordering.Contracts`**:
  - `IOrderingPartnerGateway`: `ListOrdersAsync(Guid sellerId, ...)`, `GetOrderAsync(Guid sellerId, Guid orderId)`, `AcceptOrderAsync`, `RejectOrderAsync`, `AdvanceOrderStatusAsync`, `SetFiscalKeyAsync(Guid sellerId, Guid orderId, string fiscalKey)`.
  - Novo evento de integração: `ReturnRequestedIntegrationEvent(Guid ReturnId, Guid OrderId, Guid StoreId, int OrderNumber, string Reason, long RefundAmountCents)`.
  - Campo opcional `FiscalKey` (44 dígitos numéricos, `docs/12 §3`) em `Order` e flag calculada `PartnerFallback` no `SellerOrderDto` (`RN-INT-02`).
- **`Sellers.Contracts`**:
  - `ISellerPartnerGateway`: `SetStoreStatusAsync(Guid sellerId, string action, int? pauseMinutes, string? reason)`.
  - Novo evento de integração: `StorePausedIntegrationEvent(Guid StoreId, string Reason, DateTimeOffset? Until, bool Automatic)`.
- **`Finance.Contracts`**:
  - `IFinancePartnerGateway`: `GetStatementAsync(Guid sellerId, DateOnly from, DateOnly to)`.
  - Evento de integração `PayoutPaidIntegrationEvent(Guid PayoutId, Guid StoreId, long AmountCents, DateTimeOffset PaidAt)` (pronto para disparar `payout.paid` quando houver repasse liquidado).

### 6.3 API
| Método | Rota | Permissão / Auth | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| `GET` | `/api/v1/admin/partners/applications` | `partners.manage` | `partners` | — | `200 List<PartnerAppDto>` |
| `POST` | `/api/v1/admin/partners/applications` | `partners.manage` | `partners` | — | `201 PartnerAppCreatedDto` (com segredos uma única vez) |
| `PATCH` | `/api/v1/admin/partners/applications/{appId}` | `partners.manage` | `partners` | — | `200 PartnerAppDto` |
| `POST` | `/api/v1/admin/partners/applications/{appId}/rotate-secret` | `partners.manage` | `partners` | — | `200 PartnerRotatedSecretDto` |
| `POST` | `/api/v1/admin/partners/applications/{appId}/rotate-webhook-secret` | `partners.manage` | `partners` | — | `200 PartnerRotatedWebhookSecretDto` |
| `GET` | `/api/v1/admin/partners/webhooks` | `partners.manage` | `partners` | — | `200 List<WebhookDeliveryDto>` |
| `POST` | `/api/v1/admin/partners/webhooks/process` | `partners.manage` | `partners` | — | `200 WebhookDispatchSummaryDto` |
| `GET` | `/api/v1/seller/partners/oauth/preview` | `RequireSeller` (`owner`/`manager`) | `partners` | — | `200 OAuthConsentPreviewDto` |
| `POST` | `/api/v1/seller/partners/oauth/authorize` | `RequireSeller` (`owner`/`manager`) | `partners` | — | `200 OAuthAuthorizeResultDto` (`code`, `redirectUrl`) |
| `GET` | `/api/v1/seller/partners/connections` | `RequireSeller` | `partners` | — | `200 List<StoreConnectionDto>` |
| `DELETE` | `/api/v1/seller/partners/connections/{connectionId}` | `RequireSeller` (`owner`/`manager`) | `partners` | — | `204` (`RN-INT-03`) |
| `GET` | `/api/v1/seller/partners/webhooks` | `RequireSeller` | `partners` | — | `200 List<WebhookDeliveryDto>` |
| `POST` | `/api/v1/seller/partners/webhooks/{deliveryId}/retry` | `RequireSeller` (`owner`/`manager`) | `partners` | — | `200 WebhookDeliveryDto` |
| `POST` | `/api/v1/partners/oauth/token` | `client_id` + `client_secret` | `partners` | — | `200 OAuthTokenResponseDto` (`authorization_code` + PKCE ou `refresh_token`) |
| `POST` | `/api/v1/partners/oauth/revoke` | `client_id` + `client_secret` | `partners` | — | `204` |
| `GET` | `/api/v1/partners/v1/catalog/products` | Partner Token (`catalog:read`) | `partners` | — | `200 List<PartnerProductDto>` |
| `POST` | `/api/v1/partners/v1/catalog/products/upsert` | Partner Token (`catalog:write`) | `partners` | **Obrigatória** | `200 PartnerProductDto` |
| `PATCH` | `/api/v1/partners/v1/catalog/stock` | Partner Token (`stock:write`) | `partners` | **Obrigatória** | `200 PartnerStockBatchResultDto` |
| `GET` | `/api/v1/partners/v1/orders` | Partner Token (`orders:read`) | `partners` | — | `200 List<PartnerOrderDto>` |
| `GET` | `/api/v1/partners/v1/orders/{orderId}` | Partner Token (`orders:read`) | `partners` | — | `200 PartnerOrderDto` |
| `POST` | `/api/v1/partners/v1/orders/{orderId}/accept` | Partner Token (`orders:write`) | `partners` | **Obrigatória** | `200 PartnerOrderDto` |
| `POST` | `/api/v1/partners/v1/orders/{orderId}/reject` | Partner Token (`orders:write`) | `partners` | **Obrigatória** | `200 PartnerOrderDto` |
| `POST` | `/api/v1/partners/v1/orders/{orderId}/status` | Partner Token (`orders:write`) | `partners` | **Obrigatória** | `200 PartnerOrderDto` |
| `PUT` | `/api/v1/partners/v1/orders/{orderId}/fiscal-key` | Partner Token (`orders:write`) | `partners` | **Obrigatória** | `200 PartnerOrderDto` |
| `GET` | `/api/v1/partners/v1/store/status` | Partner Token (`orders:read` ou `store:write`) | `partners` | — | `200 PartnerStoreStatusDto` |
| `POST` | `/api/v1/partners/v1/store/status` | Partner Token (`store:write`) | `partners` | **Obrigatória** | `200 PartnerStoreStatusDto` |
| `GET` | `/api/v1/partners/v1/finance/statement` | Partner Token (`finance:read`) | `partners` | — | `200 PartnerFinanceStatementDto` |

*Nota sobre idempotência*: `IdempotencyMiddleware` será estendido de forma minimalista (ou via filtro/claim `sub = ConnectionId` no esquema de autenticação do parceiro + suporte a `PUT`) para que toda rota `POST`/`PUT`/`PATCH` de `/api/v1/partners/v1/*` reutilize exatamente o `IdempotencyStore` já existente no schema `infra`, sem duplicação!

### 6.4 Banco
Novo `PartnersDbContext` no schema `partners` (migrado automaticamente pelo `DatabaseMigrator`):
- `partners.partner_applications` (índice único em `slug` e `client_id`)
- `partners.store_connections` (`seller_id`, índice único parcial em `(application_id, seller_id)` para `status = 'active'`, filtro global `IOwnedBySeller`)
- `partners.oauth_authorization_codes` (`code_hash` único, `expires_at`)
- `partners.partner_tokens` (`seller_id`, `access_token_hash` único, `refresh_token_hash` único, índice em `connection_id`)
- `partners.webhook_deliveries` (`seller_id`, índice em `(status, next_attempt_at)` para o worker, índice em `(seller_id, created_at desc)` para o painel)
- `partners.webhook_delivery_attempts` (`delivery_id` FK)
- Em `ordering.orders`: coluna aditiva `fiscal_key` (`varchar(44)`, nullable) — migração expand-only.

### 6.5 Integrações, eventos e worker de webhooks
- `PartnersEventHandlers` consome via Outbox:
  - `OrderPlacedIntegrationEvent` → enfileira `order.created` (para conexões ativas da loja com `orders:read` ou `orders:write` cuja aplicação tenha `WebhookUrl`).
  - `OrderStatusChangedIntegrationEvent` → enfileira `order.status_changed` e, quando status for `cancelled`/`rejected`/`expired`, também `order.cancelled`.
  - `CourierAssignedIntegrationEvent` → `delivery.courier_assigned`; `DeliveryStartedIntegrationEvent` → `delivery.picked_up`; `DeliveryCompletedIntegrationEvent` → `delivery.delivered`.
  - `ReturnRequestedIntegrationEvent` → `return.requested`.
  - `StorePausedIntegrationEvent` → `store.paused`.
  - `PayoutPaidIntegrationEvent` → `payout.paid`.
- `WebhookDispatcherWorker` (`BackgroundService` a cada 5 s, desligável por configuração nos testes) + `ProcessPendingWebhooksCommand` despacha entregas pendentes com `HttpClient` dedicado (timeout 10 s, validação anti-SSRF).

### 6.6 Frontend
Textos via `packages/i18n/src/pt-BR.ts`, cores exclusivamente via `@mawi-market/tokens`:
- **Backoffice (`apps/backoffice`)**:
  - Nova aba **Parceiros** (`PartnersAdmin.tsx`): lista de aplicações, formulário de cadastro (exibição única de `client_id`, `client_secret` e `webhook_secret` com alerta de cópia), ativação/suspensão, rotação de segredos e log de entregas de webhook.
- **Portal do Parceiro (`apps/partner-web`)**:
  - Nova aba **Integrações** (`IntegrationsTab.tsx`): conexões ativas da loja (escopos em chips, botão **Desconectar** com confirmação explicando `RN-INT-03`) e painel de entregas de webhooks (evento, status, código HTTP, horário, botão **Reenviar**).
  - Nova rota `/integracoes/autorizar` (`apps/partner-web/src/app/integracoes/autorizar/page.tsx`): tela de consentimento OAuth (exige login, seleciona loja, exibe aplicação + escopos legíveis em pt-BR, botões **Autorizar** e **Recusar** que redirecionam ao `redirect_uri` com `code`/`error` + `state`).
  - **Produtos** (`ProductsTab.tsx`): exibe alerta informativo quando a loja está com catálogo gerenciado por integrador (`RN-INT-01`), desabilitando criação/edição/importação e direcionando para a aba Integrações.
  - **Pedidos** (`OrdersTab.tsx`): exibe alerta de destaque (`RN-INT-02`) quando `partnerFallback === true` ("Integrador não respondeu — aceite manualmente para não perder a venda").

### 6.7 Segurança e LGPD
- Segredos nunca aparecem em logs nem em listagens (`GET`).
- Auditoria obrigatória (`IAuditTrail`) para cadastro/alteração/rotação de aplicação, concessão de consentimento OAuth, revogação de conexão e ações de parceiro sobre pedidos/loja.
- `SellerIsolationTests` cobre automaticamente todos os novos endpoints `/api/v1/seller/partners/*`; testes dedicados cobrem isolamento dos tokens em `/api/v1/partners/v1/*`.
- Payload de webhook envia apenas os dados operacionais estritamente necessários ao cumprimento do pedido pela loja (sem dados de cartão nem credenciais do cliente).

### 6.8 Observabilidade
- Logs estruturados (`applicationId`, `connectionId`, `sellerId`, `eventType`, `deliveryId`, `httpStatus`, `attempt`, `durationMs`) em autenticação de parceiro, emissão/revogação OAuth e entregas de webhook.

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| RN-PRT-03/06 | Unidade (`Partners.UnitTests`) | PKCE `S256`, assinatura e verificação HMAC-SHA256, cálculo de backoff de 24 h e validação de escopos/URIs |
| CA-PRT-01 | Integração (`PartnersTests`) | `CA_PRT_01_Backoffice_cadastra_rotaciona_e_audita_aplicacao_sem_vazar_segredo` |
| CA-PRT-02 | Integração (`PartnersTests`) | `CA_PRT_02_OAuth_PKCE_emite_e_renova_tokens_e_recusa_verifier_invalido_ou_reuso` |
| CA-PRT-03 | Integração (`PartnersTests`) | `CA_PRT_03_API_parceiros_aplica_escopos_isolamento_entre_lojas_e_idempotencia` |
| CA-PRT-04 | Integração (`PartnersTests`) | `CA_PRT_04_Catalogo_fica_somente_leitura_no_Portal_quando_integrado_e_parceiro_atualiza` |
| CA-PRT-05 | Integração (`PartnersTests`) | `CA_PRT_05_Webhook_assinado_HMAC_reenvia_em_falha_e_aparece_no_painel` |
| CA-PRT-06 | Integração (`PartnersTests`) | `CA_PRT_06_Pedido_sinaliza_fallback_no_Portal_quando_integrador_nao_aceita` |
| CA-PRT-07 | Integração (`PartnersTests`) | `CA_PRT_07_Desvincular_revoga_tokens_na_hora_cancela_webhooks_e_mantem_catalogo` |
| Isolamento | Integração (`SellerIsolationTests`) | Descoberta automática de todos os endpoints `/api/v1/seller/partners/*` |
| Arquitetura | Arquitetura (`ArchitectureTests`) | `Partners` só referencia `*.Contracts`, domínio puro, handlers internos e selados, zero referência ao MAWI Gestão |
| CA-PRT-08 | E2E Playwright (`e2e/tests/api-parceiros.spec.ts`) | Cliente integrador vincula via OAuth PKCE no Portal, envia catálogo, recebe webhook `order.created` assinado, aceita pedido e desvincula |

## 8. Tarefas
- [x] BE contratos aditivos (`Partners.Contracts`, `Catalog.Contracts`, `Ordering.Contracts`, `Sellers.Contracts`, `Finance.Contracts`) + implementações de gateway nos respectivos módulos + guarda `RN-INT-01` em `Catalog` e sinalização `RN-INT-02` + `FiscalKey` (`AddOrderFiscalKey`) em `Ordering`
- [x] BE novo módulo `Partners` (`Domain`, `Contracts`, `Application`, `Infrastructure`, `PartnersDbContext`, migração `InitialPartners`, esquema `PartnerToken`, `IdempotencyMiddleware` com suporte a `PUT`/parceiro, rate limit por app/loja, `WebhookDispatcherWorker`), registro no `ModuleCatalog` / `Mawi.Market.sln` e permissão `partners.manage` no `DemoData`
- [x] BE `Partners.UnitTests` (5/5), `PartnersTests` (`CA_PRT_01..07`), `SellerIsolationTests` (3/3) e `ArchitectureTests` (49/49) — total 167/167 integração
- [x] FE regenerar `@mawi-market/api-client` (327 arquivos), adicionar chaves `pt-BR` em `@mawi-market/i18n`, criar aba **Parceiros** no Backoffice (`PartnersAdmin.tsx`), aba **Integrações** (`IntegrationsTab.tsx`) e tela OAuth `/integracoes/autorizar` no Portal, e banners `RN-INT-01`/`RN-INT-02` em `ProductsTab`/`OrdersTab`
- [x] QA cliente E2E `e2e/tests/api-parceiros.spec.ts` (`CA-PRT-08`, 1 passed), `dotnet test` (167/167 integração, 49/49 arquitetura, 5/5 `Partners.UnitTests`) e `turbo run lint typecheck test` (39/39)
- [x] DOCS fechar `SPEC-PRT-001`, `docs/specs/README.md` e `docs/90-roadmap-checklists.md` (`F3-BE-04`)

## 9. Decisões aprovadas (dono do produto)
1. **Escopo de `catalog:write` nesta etapa**: aprovado — foco no **catálogo de varejo** (`Product` + variações/SKU da `SPEC-CAT-002`), deixando cardápio com complementos para evolução futura (`SPEC-PRT-002`).
2. **Formato do token OAuth de parceiro**: aprovado — **token opaco aleatório armazenado como hash SHA-256** (`mpat_...`, TTL 1 h + `refresh_token` rotativo de 30 dias), garantindo revogação instantânea (`RN-INT-03`).
3. **Bloqueio de catálogo integrado (`RN-INT-01`)**: aprovado — com `catalog:write` ativo, bloqueio de edição/exclusão/importação de produtos e ajuste de estoque no Portal (`409 catalog.managed_by_partner`), mantendo visualização e desconexão imediata na aba Integrações (`RN-INT-03`).

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial da API de Parceiros (`F3-BE-04`) | Antigravity |
| 2026-12-15 | 1.0 | Aprovada e implementada (`partners`, OAuth PKCE, webhooks HMAC, `RN-INT-01..03`, Backoffice, Portal e E2E `CA-PRT-08`) | Antigravity |
