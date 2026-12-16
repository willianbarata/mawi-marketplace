# SPEC-CHT-001 — Módulo `chat`: conversas por anúncio, propostas e alertas de segurança

Status: **Aprovada · implementada (v1.0)** (dono do produto, 2026-12-16)
Módulo: `chat` (integrado com `listings`, `trust`, `notifications`/SignalR, `identity`, `audit` e `web`) · Fase: F4 — Desapega (Bloco C — Etapa 20, `F4-BE-02`) · Autor: Antigravity · Data: 2026-12-16
Specs relacionadas: [docs/30-classificados.md](../30-classificados.md) (§4 `RN-CLS-08`), [docs/20-nucleo.md](../20-nucleo.md) (§20.6 `RN-TNS-04`, `CA-TNS-02`), [SPEC-CLS-001](SPEC-CLS-001-ciclo-do-anuncio.md), [SPEC-TNS-001](SPEC-TNS-001-confianca-moderacao-e-denuncias.md), [SPEC-RT-001](SPEC-RT-001-tempo-real-e-push.md)

## 1. Contexto e problema
No Desapega, o telefone e o endereço exato do anunciante PF nunca são expostos na vitrine (`docs/03 §2`, `RN-CLS-06`). Todo contato entre comprador interessado e anunciante acontece pelo **chat interno** vinculado ao anúncio, com entrega em tempo real via SignalR, envio de texto/foto/localização aproximada para encontro, propostas de preço com aceite/recusa, marcação "vendido para esta pessoa" e **alertas automáticos de segurança** quando aparecerem pedidos de pagamento fora do app, telefones, links ou padrões de golpe (`RN-TNS-04`).

Atores envolvidos (`docs/01`):
- **A01 (Comprador)**: inicia conversa a partir de um anúncio publicado, troca mensagens, envia foto/localização aproximada ou faz proposta de preço, denuncia mensagens suspeitas ou bloqueia a contraparte.
- **A02 (Anunciante)**: responde interessados (inclusive com respostas rápidas), aceita/recusa propostas, marca o item como vendido para aquele comprador específico e pode bloquear/denunciar.

## 2. Histórias de usuário
- **US-CHT-01 (Conversa por anúncio em tempo real)**: como **comprador**, quero iniciar uma conversa direto da página do anúncio e trocar mensagens instantâneas (texto, foto sem EXIF ou ponto de encontro aproximado) sem precisar expor meu telefone pessoal.
- **US-CHT-02 (Proposta de preço)**: como **comprador**, quero enviar uma proposta de preço estruturada dentro do chat; como **anunciante**, quero aceitar ou recusar com 1 clique.
- **US-CHT-03 (Alertas de segurança sem bloqueio)**: como **usuário**, quero ver um alerta visível sempre que uma mensagem pedir pagamento fora do app, enviar link externo, telefone ou padrão de golpe (`RN-TNS-04`, `CA-TNS-02`), sem que a plataforma trave minha conversa.
- **US-CHT-04 (Vendido para esta pessoa)**: como **anunciante**, quero marcar o anúncio como vendido para o comprador daquela conversa (preparando avaliações mútuas).
- **US-CHT-05 (Bloqueio, denúncia e privacidade LGPD)**: como **usuário**, quero poder bloquear o outro participante, denunciar uma mensagem e apagar a conversa da minha lista mantendo o histórico preservado pelo prazo legal/de disputa (`RN-CLS-08`).

## 3. Regras de negócio
- **RN-CHT-01 (Isolamento estrito dos participantes)**: uma conversa pertence exclusivamente ao par `(ListingId, BuyerAccountId, SellerAccountId)` (única por anúncio + comprador). **Somente** `BuyerAccountId` e `SellerAccountId` podem listar, ler, enviar mensagens, responder propostas ou entrar no grupo SignalR `chat:{conversationId}`. Qualquer terceiro recebe `404 chat.conversation_not_found` (e falha na autorização do hub SignalR). O anunciante não pode abrir conversa consigo mesmo (`409 chat.cannot_chat_own_listing`).
- **RN-CHT-02 (Tipos de mensagem e EXIF)**:
  - `text`: até 1.500 caracteres.
  - `photo`: imagem enviada pelo `IImageProcessor` (SkiaSharp, EXIF removido) + `IFileStorage` em `private/chat/{conversationId}/{messageId}...` (ou servida apenas aos participantes).
  - `location`: ponto aproximado de encontro (`label`, `approxLatitude`, `approxLongitude` arredondados para 3 casas ≈ 110 m).
  - `offer`: proposta de preço (`offerPriceCents > 0`, `offerStatus = pending | accepted | rejected | withdrawn`). Só o comprador envia proposta e só o vendedor aceita/recusa (comprador pode retirar enquanto `pending`).
  - `system`: eventos estruturados da conversa (ex.: `"Proposta de R$ 350,00 aceita"`, `"Anúncio marcado como vendido para este comprador"`).
- **RN-CHT-03 (Alertas de segurança — `RN-TNS-04` / `CA-TNS-02`)**: toda mensagem `text` passa pelo `ITextSafetyAnalyzer.AnalyzeAsync` (do módulo `trust`). O envio **nunca é bloqueado**, mas os alertas retornados (`off_platform_payment`, `scam_pattern`, `external_link`, `external_contact`) ficam gravados em `SafetyAlertsJson` na própria mensagem, são entregues em tempo real no payload e exibidos como banner de segurança no chat.
- **RN-CHT-04 (Bloqueio entre participantes)**: qualquer participante pode bloquear a conversa (`BlockedByAccountId`). Enquanto bloqueada, nenhum dos dois envia novas mensagens (`409 chat.conversation_blocked`), mas ambos continuam vendo o histórico anterior; apenas quem bloqueou pode desbloquear.
- **RN-CHT-05 (Denúncia de mensagem)**: integra com o módulo `trust` (criando `TrustReport` com `targetType = "message"`, `targetId = messageId`), mantendo a trilha na fila de moderação.
- **RN-CHT-06 (Vendido para esta pessoa)**: somente o vendedor pode acionar `POST /api/v1/me/chat/conversations/{id}/mark-sold`; aciona `IListingModerationCallback` / `IListingSaleService` (novo método em `Listings.Contracts` para marcar `Sold` com `SoldToAccountId = BuyerAccountId`) e registra mensagem de sistema na conversa.
- **RN-CLS-08 (Retenção e "apagar só para mim")**: apagar uma conversa grava `BuyerDeletedAt` ou `SellerDeletedAt` (soft delete por participante). A conversa some da caixa de entrada de quem apagou, mas continua visível para a outra parte e retida no banco pelo prazo de disputa + prazo legal (padrão 180 dias configuráveis em `ChatOptions.RetentionDays`). Se a outra parte enviar nova mensagem (e não houver bloqueio), a conversa reaparece para o destinatário a partir daquele momento.
- **Tempo real (SignalR — `SPEC-RT-001`)**:
  - Novo grupo `RealtimeGroups.Chat(conversationId) = "chat:{conversationId}"` e eventos `RealtimeEvents.ChatMessageReceived`, `RealtimeEvents.ChatOfferUpdated`.
  - Autorização de entrada no hub estende `IRealtimeGroupAuthorizer` (via porta `IChatGroupAuthorizer` em `Chat.Contracts` ou extensão opcional) garantindo `RN-CHT-01` também no WebSocket!
  - Push para o destinatário via `Notifications` (respeitando preferências).

## 4. Critérios de aceite (viram testes)
- **CA-CHT-01 (Isolamento de participantes)**: **Dado** uma conversa entre comprador A e vendedor B, **quando** um terceiro usuário C tenta ler mensagens, enviar mensagem, responder proposta ou entrar no grupo SignalR da conversa, **então** todas as operações são negadas (`404` na API e recusa no hub).
- **CA-CHT-02 (Proposta de preço e aceite/recusa)**: **Dado** uma conversa ativa, **quando** comprador envia proposta de R$ 350 e vendedor aceita (e outro usuário ou comprador tenta aceitar), **então** só o vendedor pode decidir, o status muda para `accepted` e uma mensagem de sistema é registrada.
- **CA-CHT-03 (Alertas de segurança `RN-TNS-04`)**: **Dado** uma mensagem com `"me paga por fora no Pix pelo whats (11) 98888-7777"`, **quando** enviada no chat, **então** a mensagem é gravada e entregue normalmente (sem bloqueio), traz `safetyAlerts` (`off_platform_payment`, `external_contact`) e grava `RiskSignal` no módulo `trust`.
- **CA-CHT-04 (Apagar só para mim — `RN-CLS-08`)**: **Dado** uma conversa com mensagens, **quando** comprador apaga a conversa, **então** ela some da lista do comprador mas continua intacta para o vendedor e no banco de dados.
- **CA-CHT-05 (Bloqueio e "vendido para esta pessoa")**: **Dado** uma conversa ativa, **quando** o vendedor marca como vendido para o comprador, **então** o anúncio muda para `sold` com `SoldToAccountId = comprador` e sai da vitrine; **quando** um participante bloqueia a conversa, **então** novas mensagens retornam `409 chat.conversation_blocked`.
- **CA-CHT-06 (Foto sem EXIF no chat)**: **Dado** um JPEG com EXIF/GPS enviado no chat, **então** o arquivo salvo não contém EXIF e só é acessível pelos dois participantes da conversa.

## 5. Fora de escopo desta etapa
- Pagamento protegido com custódia dentro do chat (Etapa 36 — F7, depende de `ADR-005`).
- Telas nativas de chat no app mobile `apps/mobile` (entram consolidadas na Etapa 23 conforme o plano, reaproveitando os mesmos endpoints e cliente SignalR).

## 6. Desenho técnico

### 6.1 Módulos e contratos
- Novo módulo **`Chat`** (`Mawi.Market.Modules.Chat.{Contracts,Domain,Application,Infrastructure}`):
  - `Chat.Contracts`: `ChatModuleInfo` (`Code = "chat"`, `Schema = "chat"`), `IChatGroupAuthorizer`, integração `ChatMessageSentIntegrationEvent`.
  - Consome `Listings.Contracts` (`IListingModerationCallback` + novo `MarkSoldToBuyerAsync` em `IListingChatGateway`), `Trust.Contracts` (`ITextSafetyAnalyzer`), `Identity.Contracts` (`IAccountDirectory`), `Audit.Contracts` (`IAuditTrail`) e `IRealtimePublisher`.
- Extensão mínima em `Mawi.Market.Application` (`RealtimeGroups.Chat`, `RealtimeEvents.ChatMessageReceived` / `ChatOfferUpdated`) e `MarketHub` (`JoinChat` / `LeaveChat` verificando `IChatGroupAuthorizer`).

### 6.2 Endpoints (`/api/v1/me/chat/*` — todos `.RequireAuthorization()`)
- `GET /api/v1/me/chat/conversations` — caixa de entrada do usuário (exclui conversas apagadas pelo próprio usuário, ordena pela última mensagem, traz contagem de não lidas).
- `POST /api/v1/me/chat/conversations` — abre ou reutiliza conversa para `{ listingId, initialMessage? }`.
- `GET /api/v1/me/chat/conversations/{id}` — detalhe da conversa + últimas mensagens + respostas rápidas sugeridas.
- `POST /api/v1/me/chat/conversations/{id}/messages` — envia mensagem de texto, localização aproximada ou proposta de preço.
- `POST /api/v1/me/chat/conversations/{id}/photos` — envia foto no chat (`multipart/form-data`, EXIF removido via SkiaSharp).
- `GET /api/v1/me/chat/conversations/{id}/photos/{messageId}` — baixa foto privada do chat (somente os 2 participantes).
- `POST /api/v1/me/chat/conversations/{id}/offers/{messageId}/respond` — vendedor aceita ou recusa proposta (`{ accept: true|false }`).
- `POST /api/v1/me/chat/conversations/{id}/read` — marca mensagens como lidas.
- `POST /api/v1/me/chat/conversations/{id}/block` / `unblock` — bloqueia/desbloqueia a conversa.
- `POST /api/v1/me/chat/conversations/{id}/mark-sold` — vendedor marca anúncio vendido para o comprador desta conversa.
- `DELETE /api/v1/me/chat/conversations/{id}` — apaga apenas para quem solicitou (`RN-CLS-08`).

### 6.3 Banco de dados (`schema chat`, migração `InitialChat`)
- `chat.conversations`: `id`, `listing_id`, `listing_title`, `listing_slug`, `buyer_account_id`, `seller_account_id`, `blocked_by_account_id`, `buyer_deleted_at`, `seller_deleted_at`, `buyer_last_read_at`, `seller_last_read_at`, `last_message_at`, `created_at`, índice único `(listing_id, buyer_account_id)`.
- `chat.messages`: `id`, `conversation_id`, `sender_account_id`, `kind`, `body`, `photo_key`, `location_label`, `approx_latitude`, `approx_longitude`, `offer_price_cents`, `offer_status`, `safety_alerts_json` (`jsonb`), `created_at`, índice `(conversation_id, created_at)`.

### 6.4 Frontend (`apps/web`)
- Em `/desapega/[slug]`: botão **Conversar com o anunciante** (abre/reutiliza conversa e navega para `/mensagens/[id]`).
- Nova página `/mensagens` (caixa de entrada) e `/mensagens/[id]` (thread em tempo real com SignalR + fallback polling, respostas rápidas, envio de proposta de preço com botões Aceitar/Recusar, alertas de segurança `RN-TNS-04` em destaque, botões Bloquear, Denunciar mensagem e "Marcar como vendido para este comprador").
- Link **Mensagens** no cabeçalho (`WebSession.tsx`) quando autenticado.

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| RN-CHT-01..06, RN-CLS-08 | Unidade (`Chat.UnitTests`) | Regras de participante, transições de proposta, bloqueio, arredondamento de ponto de encontro e soft-delete individual |
| CA-CHT-01..06 | Integração (`ChatTests`) | `CA_CHT_01` a `CA_CHT_06` cobrindo isolamento (REST + SignalR), propostas, alertas `RN-TNS-04`, apagar só para mim, bloqueio, vendido para comprador e foto sem EXIF |
| Arquitetura | Arquitetura (`ArchitectureTests`) | `Chat` respeita fronteiras de `*.Contracts` e handlers internos selados |
| E2E | Playwright (`e2e/tests/chat-desapega.spec.ts`) | Comprador abre chat pelo anúncio, envia mensagem com "paga por fora no Pix" (alerta exibido), envia proposta, vendedor aceita em tempo real e marca como vendido para o comprador |

## 8. Tarefas
- [x] BE estender `RealtimeGroups`/`RealtimeEvents`/`MarketHub` para grupos `chat:{id}` e `Listings.Contracts` com `MarkSoldToBuyerAsync`
- [x] BE criar módulo `Chat` (`Contracts`, `Domain`, `Application`, `Infrastructure`, `ChatDbContext`, migração `InitialChat`) e registrar no `ModuleCatalog`/`Mawi.Market.sln`
- [x] BE `Chat.UnitTests` (4/4), `ChatTests` (`CA_CHT_01..06`, 6/6) e `ArchitectureTests` (58/58)
- [x] FE regenerar `@mawi-market/api-client`, adicionar chaves `chat.*` em `@mawi-market/i18n`, criar `/mensagens`, `/mensagens/[id]` e botão no `/desapega/[slug]` em `apps/web`
- [x] QA E2E `e2e/tests/chat-desapega.spec.ts` (1/1), `dotnet test` e `turbo run lint typecheck test` (39/39)
- [x] DOCS fechar `SPEC-CHT-001`, `docs/specs/README.md` e `docs/90-roadmap-checklists.md` (`F4-BE-02`)

## 9. Decisões aprovadas (2026-12-16)
1. **Respostas rápidas padrão no chat**: **aprovado** — 4 atalhos configuráveis em `ChatOptions.QuickReplies`.
2. **Retenção legal (`RN-CLS-08`)**: **aprovado** — retenção de 180 dias e exclusão individual (`BuyerDeletedAt`/`SellerDeletedAt`).
3. **Escopo de telas nesta etapa**: **aprovado** — `/mensagens`, `/mensagens/[id]` (SignalR em tempo real) e botão no `/desapega/[slug]` em `apps/web`.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-16 | 0.1 | Proposta inicial do módulo `chat` (`F4-BE-02`, Etapa 20) | Antigravity |
| 2026-12-16 | 1.0 | Implementação concluída: módulo `Chat`, grupos SignalR `chat:{id}`, alertas `RN-TNS-04`, propostas, foto sem EXIF, UI `/mensagens` + `/mensagens/[id]`, 4/4 unit, 6/6 integração, 58/58 arquitetura, 39/39 turbo e E2E `chat-desapega.spec.ts` | Antigravity |
