# SPEC-INT-001 — Conector MAWI Gestão ↔ MAWI Marketplace (contrato de integração)

Status: **Aprovada** (dono do produto, 2026-12-16 — contrato pronto para implementação no repositório do MAWI Gestão)
Módulo: Conector no repositório do **MAWI Gestão** (consome o módulo `partners` do MAWI Marketplace) · Fase: F3 (Bloco B — Etapa 16, `F3-BE-05`) · Autor: Antigravity · Data: 2026-12-16
Specs relacionadas: [SPEC-PRT-001](SPEC-PRT-001-api-de-parceiros.md) (implementada v1.0), [docs/12-integracao-mawi-gestao.md](../12-integracao-mawi-gestao.md), [ADR-001](../adr/ADR-001-separacao-do-mawi-gestao.md), [SPEC-CAT-002](SPEC-CAT-002-catalogo-varejo.md), [SPEC-MKT-001](SPEC-MKT-001-carrinho-multiloja-e-recusa-parcial.md), [SPEC-MKT-002](SPEC-MKT-002-devolucao-e-arrependimento.md), [SPEC-FIN-001](SPEC-FIN-001-financeiro-da-loja.md)

> [!IMPORTANT]
> **Fronteira de repositório (`ADR-001`)**: esta spec define exclusivamente o **contrato oficial** a ser implementado no repositório do **MAWI Gestão** (como mais um adaptador de canal de venda). Nenhum código do MAWI Gestão é escrito ou referenciado no repositório do MAWI Marketplace, e não existe nenhum atalho privado fora da API de Parceiros (`/api/v1/partners/...`).

## 1. Contexto e problema
Com a API de Parceiros (`SPEC-PRT-001`) pronta no MAWI Marketplace, o **MAWI Gestão** será o primeiro integrador oficial (`docs/12 §1` e `§3`). O objetivo é permitir que um lojista já cliente do MAWI Gestão habilite o canal **"MAWI Marketplace"** em poucos cliques — sincronizando catálogo, preços, estoque, pedidos (KDS/impressão), chave fiscal (NFC-e/NF-e), horário/pausa e conciliação financeira — sem redigitar informações em duas telas.

Atores envolvidos (`docs/01`):
- **A03 (Lojista / Gerente no MAWI Gestão)**: ativa o canal "MAWI Marketplace", autoriza a loja via OAuth 2.0 + PKCE, mapeia categorias uma única vez, marca produtos para o canal, configura margem de segurança de estoque e opera pedidos direto no Gestão.
- **A07 (Operação MAWI)**: cadastra a aplicação oficial "MAWI Gestão" no Backoffice do Marketplace (`partners.manage`) e entrega `client_id`, `client_secret` e `webhook_secret` para o cofre de segredos do ambiente do Gestão.

## 2. Histórias de usuário
- **US-INT-01 (Vincular loja)**: como **lojista no MAWI Gestão**, quero clicar em **"Vender no MAWI"**, aprovar as permissões na tela do Marketplace e escolher quais unidades/categorias publicar, para conectar minha loja em menos de 2 minutos.
- **US-INT-02 (Catálogo e estoque em tempo real)**: como **lojista**, quero marcar produtos para o canal MAWI e ver preços, promoções e saldos (descontando minha margem de segurança) atualizados automaticamente no Marketplace.
- **US-INT-03 (Pedidos no KDS/PDV)**: como **atendente**, quero que pedidos pagos do Marketplace entrem automaticamente na fila de pedidos/KDS/impressão do Gestão e que aceitar, recusar ou avançar status lá atualize o Marketplace na hora.
- **US-INT-04 (Chave fiscal)**: como **lojista**, quero que a NFC-e/NF-e emitida no Gestão tenha sua chave de 44 dígitos enviada automaticamente ao pedido correspondente no Marketplace.
- **US-INT-05 (Conciliação financeira e status da loja)**: como **financeiro/gerente**, quero importar o extrato do período para conciliação no Gestão e abrir/fechar/pausar a loja no Marketplace direto pelo painel do Gestão.

## 3. Regras de negócio
- **RN-INT-01 (Fonte única da verdade no catálogo)**: com a conexão ativa contendo `catalog:write`, o Marketplace bloqueia edição manual do catálogo de varejo e estoque no Portal (`409 catalog.managed_by_partner`); o MAWI Gestão é a fonte única de preço, variação e saldo.
- **RN-INT-02 (Continuidade em caso de queda do integrador)**: se o MAWI Gestão ficar indisponível (webhook `order.created` falhar ou não houver aceite no prazo de fallback), o Marketplace destaca o pedido no Portal para aceite manual (`partnerFallback = true`). Quando o Gestão voltar, deve reconciliar pedidos ativos via `GET /api/v1/partners/v1/orders?activeOnly=true` e aceitar/sincronizar o estado atual sem duplicar pedidos.
- **RN-INT-03 (Desvinculação segura)**: ao desvincular no Gestão (via `POST /api/v1/partners/oauth/revoke`) ou no Portal do Marketplace, os tokens expiram imediatamente, o Gestão para de enviar atualizações e o catálogo permanece publicado no Marketplace.
- **RN-INT-04 (Margem de segurança de estoque)**: o conector calcula `stockToSend = Math.Max(0, saldoDisponivelGestao - margemSegurancaConfigurada)` antes de chamar `PATCH /api/v1/partners/v1/catalog/stock`, evitando ruptura por venda simultânea no balcão físico.
- **RN-INT-05 (Mapeamento único de categorias)**: cada categoria do Gestão usada no canal MAWI é mapeada uma vez para uma `categoryId` válida da vertical `stores` (`GET /api/v1/public/categories?vertical=stores`). Produtos sem categoria mapeada não são enviados e aparecem com pendência no painel do Gestão.
- **RN-INT-06 (Idempotência e verificação obrigatória de assinatura)**: toda escrita do conector envia `Idempotency-Key` determinístico (ex.: `gestao:{tenantId}:{entidade}:{versao}`), e todo webhook recebido tem assinatura `X-Mawi-Signature` + anti-replay `X-Mawi-Timestamp` (±300 s) validados **antes** de processar o payload.
- **RN-INT-07 (Renovação silenciosa de token com rotação)**: o `access_token` (`mpat_...`) vale 60 min e o `refresh_token` (`mprt_...`) vale 30 dias com **rotação a cada uso**. O conector deve persistir atomicamente o novo par `(access_token, refresh_token)` usando lock distribuído por unidade/loja para evitar corrida de refresh.

## 4. Critérios de aceite (viram testes no MAWI Gestão + E2E fluxo 9)
- **CA-INT-01 (Vínculo OAuth 2.0 + PKCE `S256`)**: **Dado** uma unidade do Gestão sem vínculo, **quando** o lojista clica em "Vender no MAWI" e aprova o consentimento em `/integracoes/autorizar`, **então** o conector troca `code` + `code_verifier` por tokens, armazena-os criptografados por unidade e exibe o status "Conectado" com o `sellerId` vinculado.
- **CA-INT-02 (Sincronização de catálogo e estoque com margem)**: **Dado** um produto com 2 variações (SKU) marcado para o canal MAWI e margem de segurança 2, **quando** o saldo no Gestão muda de 10 para 7, **então** o conector envia `stockOnHand = 5` via `PATCH /api/v1/partners/v1/catalog/stock` com `Idempotency-Key` e o Marketplace reflete o novo saldo.
- **CA-INT-03 (Recebimento de webhook `order.created` assinado e aceite no Gestão)**: **Dado** um pedido pago no Marketplace, **quando** chega o webhook `order.created`, **então** o conector valida HMAC-SHA256 + janela de ±300 s (rejeitando com `401` se inválido), cria o pedido no canal "MAWI" do Gestão de forma idempotente pelo `X-Mawi-Delivery`/`orderId` e envia `POST /api/v1/partners/v1/orders/{orderId}/accept` ao ser aceito no KDS.
- **CA-INT-04 (Envio da chave NFC-e/NF-e)**: **Dado** um pedido do canal MAWI com NFC-e/NF-e autorizada no Gestão, **quando** a emissão conclui, **então** o conector envia a chave de 44 dígitos em `PUT /api/v1/partners/v1/orders/{orderId}/fiscal-key`.
- **CA-INT-05 (Reconciliação após queda — `RN-INT-02`)**: **Dado** um webhook `order.created` perdido durante indisponibilidade temporária do Gestão, **quando** o serviço volta (ou recebe reenvio exponencial do Marketplace), **então** a reconciliação periódica (`GET /api/v1/partners/v1/orders?activeOnly=true`) importa pedidos ausentes sem duplicidade e respeita pedidos já aceitos manualmente no Portal.
- **CA-INT-06 (Conciliação financeira e controle de loja)**: **Dado** um fechamento mensal no Gestão, **quando** consulta `GET /api/v1/partners/v1/finance/statement?month=AAAA-MM`, **então** importa bruto, comissão, líquido e débitos por pedido para conciliação; **quando** o gerente pausa a loja no Gestão, `POST /api/v1/partners/v1/store/status` atualiza o Marketplace imediatamente.

## 5. Fora do escopo (desta etapa)
- Alteração de código no repositório do MAWI Gestão por este agente (`docs/91` regra inegociável).
- Sincronização de cardápio com complementos/meio-a-meio (reservado para `SPEC-PRT-002`).
- Provisionamento de staging conjunto para rodar o E2E fluxo 9 (depende de `F0-OP-04` — dono do produto).

## 6. Contrato técnico completo (API já implementada em `SPEC-PRT-001`)

### 6.1 Credenciais e configuração da aplicação no Backoffice
1. Operação MAWI cria a aplicação **"MAWI Gestão"** em `POST /api/v1/admin/partners/applications` (ou aba **Parceiros** do Backoffice):
   - `slug`: `mawi-gestao`
   - `redirectUris`: `["https://<app-gestao>/integracoes/mawi-marketplace/callback"]` (em dev: `http://localhost:<porta>/...`)
   - `webhookUrl`: `"https://<api-gestao>/webhooks/mawi-marketplace"`
   - `allowedScopes`: `["catalog:read", "catalog:write", "stock:write", "orders:read", "orders:write", "store:write", "finance:read"]`
2. Guardar no cofre do MAWI Gestão: `clientId` (`mawi_app_...`), `clientSecret` (`mawi_sec_...`) e `webhookSecret` (`whsec_...`).

### 6.2 Fluxo OAuth 2.0 + PKCE (`S256`)
1. **Redirecionamento do navegador do lojista**:
   ```
   GET <PORTAL_URL>/integracoes/autorizar
     ?client_id=<clientId>
     &redirect_uri=<redirectUri>
     &scope=catalog:read%20catalog:write%20stock:write%20orders:read%20orders:write%20store:write%20finance:read
     &state=<nonce_csrf_por_unidade>
     &code_challenge=<BASE64URL(SHA256(code_verifier))>
     &code_challenge_method=S256
   ```
2. **Callback no Gestão**: recebe `?code=mpac_...&state=...` (ou `?error=access_denied&state=...`), valida `state`.
3. **Troca do código por tokens** (`POST /api/v1/partners/oauth/token`):
   ```json
   {
     "grantType": "authorization_code",
     "clientId": "mawi_app_...",
     "clientSecret": "mawi_sec_...",
     "code": "mpac_...",
     "redirectUri": "https://...",
     "codeVerifier": "<verifier_43_a_128_chars>",
     "refreshToken": null
   }
   ```
   Resposta `200`:
   ```json
   {
     "accessToken": "mpat_...",
     "tokenType": "Bearer",
     "expiresIn": 3600,
     "refreshToken": "mprt_...",
     "scope": "catalog:read catalog:write ...",
     "sellerId": "01938c4e-..."
   }
   ```
4. **Renovação** (`POST /api/v1/partners/oauth/token` com `grantType: "refresh_token"` e `refreshToken: "mprt_..."`) — sempre grava o novo `refreshToken` retornado (o anterior é revogado na hora).
5. **Desvinculação** (`POST /api/v1/partners/oauth/revoke` com `clientId`, `clientSecret`, `token`).

### 6.3 Endpoints consumidos pelo conector (`/api/v1/partners/v1/*`)
Todas as chamadas autenticam com `Authorization: Bearer mpat_...`. Toda escrita (`POST`, `PUT`, `PATCH`) exige `Idempotency-Key` (até 100 caracteres, escopado por conexão).

| Fluxo | Método e rota | Escopo | Notas de contrato |
|---|---|---|---|
| Árvore de categorias (mapeamento) | `GET /api/v1/public/categories?vertical=stores` | público | Cachear localmente (ex.: 1 h) para a tela de mapeamento do Gestão |
| Listar produtos sincronizados | `GET /api/v1/partners/v1/catalog/products` | `catalog:read` | Reconciliação inicial |
| Criar/atualizar produto e variações | `POST /api/v1/partners/v1/catalog/products/upsert` | `catalog:write` | Match por SKU normalizado; respeita regra de promoção 30d (`RN-MKT-02`) e licença regulada |
| Atualizar estoque em lote (até 200 SKUs) | `PATCH /api/v1/partners/v1/catalog/stock` | `stock:write` | Corpo `{ "items": [{ "sku": "...", "stockOnHand": 5 }] }`; retorna `{ "updated": N, "failures": [...] }` |
| Listar pedidos (reconciliação) | `GET /api/v1/partners/v1/orders?activeOnly=true&days=7` | `orders:read` | Polling de segurança (ex.: a cada 2 min) complementar aos webhooks |
| Detalhe do pedido | `GET /api/v1/partners/v1/orders/{orderId}` | `orders:read` | Hidratação após receber webhook |
| Aceitar pedido | `POST /api/v1/partners/v1/orders/{orderId}/accept` | `orders:write` | Corpo `{ "prepMinutes": 30 }` (opcional; usa padrão da loja se nulo) |
| Recusar pedido | `POST /api/v1/partners/v1/orders/{orderId}/reject` | `orders:write` | Corpo `{ "reason": "..." }` (obrigatório; aciona estorno/estoque no Marketplace) |
| Avançar status | `POST /api/v1/partners/v1/orders/{orderId}/status` | `orders:write` | Corpo `{ "status": "preparing" \| "ready" \| "out_for_delivery" \| "delivered", "pickupCode": "1234" }` (`pickupCode` obrigatório em `delivered` para retirada na loja) |
| Enviar chave NFC-e/NF-e | `PUT /api/v1/partners/v1/orders/{orderId}/fiscal-key` | `orders:write` | Corpo `{ "fiscalKey": "<44 dígitos numéricos>" }` |
| Consultar status da loja | `GET /api/v1/partners/v1/store/status` | `orders:read` ou `store:write` | Retorna `{ "state": "open" \| "closed" \| "paused" \| "closed_manually", "until": ... }` |
| Abrir/fechar/pausar loja | `POST /api/v1/partners/v1/store/status` | `store:write` | Corpo `{ "action": "open" \| "close" \| "pause" \| "resume", "pauseMinutes": 30, "reason": "..." }` |
| Extrato financeiro mensal | `GET /api/v1/partners/v1/finance/statement?month=AAAA-MM` | `finance:read` | Retorna totais (`grossCents`, `refundedGrossCents`, `commissionCents`, `netCents`, `openDebitCents`) e `entries[]` por pedido |

### 6.4 Contrato de Webhooks (Marketplace → MAWI Gestão)
Cabeçalhos enviados em todo `POST <webhookUrl>`:
- `X-Mawi-Event`: `order.created`, `order.status_changed`, `order.cancelled`, `delivery.courier_assigned`, `delivery.picked_up`, `delivery.delivered`, `return.requested`, `store.paused`, `payout.paid`
- `X-Mawi-Delivery`: UUID único da entrega (usar como chave de idempotência no receptor)
- `X-Mawi-Timestamp`: Unix epoch em segundos
- `X-Mawi-Signature`: `t=<timestamp>,v1=<hex_lowercase(HMAC-SHA256(webhookSecret, "<timestamp>.<rawBody>"))>`

Regras para o receptor no MAWI Gestão:
1. Ler o corpo bruto (`rawBody`) sem re-serializar JSON antes de calcular o HMAC.
2. Rejeitar com `401` se `|nowUnix - timestamp| > 300` ou se a assinatura não bater (usando comparação em tempo constante; durante rotação de segredo, aceitar temporariamente o segredo anterior se configurado).
3. Responder `2xx` em até **5 segundos** (enfileirar processamento pesado em background no Gestão; timeout do Marketplace é 10 s).
4. Em caso de falha, o Marketplace reenvia automaticamente em `+1m, +5m, +15m, +1h, +3h, +6h, +13h` (até 24 h) e permite reenvio manual no painel do Portal.

Envelope JSON padrão:
```json
{
  "id": "<eventId>",
  "event": "order.created",
  "sellerId": "<storeId>",
  "occurredAt": "2026-12-16T10:30:00Z",
  "data": {
    "orderId": "...",
    "number": 42,
    "totalCents": 11990,
    "paymentMethod": "pix"
  }
}
```
Ao receber `order.created`, o conector deve chamar `GET /api/v1/partners/v1/orders/{orderId}` para obter as linhas completas, cliente, endereço/modalidade (`delivery` ou `pickup`) e criar o pedido na fila do Gestão.

### 6.5 Tratamento de erros e limites
- `401 Unauthorized`: renovar com `refresh_token` uma vez; se falhar novamente, marcar canal como **"Reconexão necessária"** e notificar o lojista no Gestão (`RN-INT-03`).
- `429 Too Many Requests`: respeitar backoff exponencial (limites padrão: 600 req/min por app e 120 req/min por loja).
- `409 Conflict` em `orders/{id}/accept`: pedido já aceito manualmente no Portal (`RN-INT-02`) ou expirado — consultar `GET /orders/{id}` e sincronizar o estado local sem gerar erro crítico.

## 7. Plano de testes (no repositório do MAWI Gestão + staging)
| CA | Tipo de teste | Cenário |
|---|---|---|
| CA-INT-01 | Integração (Gestão) | Fluxo OAuth PKCE `S256`, validação de `state`, armazenamento seguro e rotação de `refresh_token` |
| CA-INT-02 | Unidade + Integração (Gestão) | Cálculo de margem de segurança, envio em lote `PATCH /catalog/stock` com `Idempotency-Key` e tratamento de falhas parciais por SKU |
| CA-INT-03 | Integração (Gestão) | Verificação HMAC-SHA256 + anti-replay 300 s, deduplicação por `X-Mawi-Delivery`, criação do pedido no KDS e envio do aceite |
| CA-INT-04 | Integração (Gestão) | Emissão NFC-e/NF-e aciona `PUT /orders/{id}/fiscal-key` com 44 dígitos |
| CA-INT-05 | Integração (Gestão) | Simulação de indisponibilidade e reconciliação via `GET /orders?activeOnly=true` respeitando aceite manual prévio (`RN-INT-02`) |
| CA-INT-06 | Integração (Gestão) | Importação do extrato mensal `GET /finance/statement` e comando de pausa/abertura `POST /store/status` |
| Fluxo 9 (`F3-QA-01`) | E2E entre os dois produtos (staging) | Produto criado no Gestão → publicado no Marketplace → pedido pago no Marketplace → aceito no Gestão → chave fiscal enviada → extrato conciliado |

## 8. Tarefas (para o repositório do MAWI Gestão)
- [ ] GESTÃO — Cadastro de canal "MAWI Marketplace" com configuração de credenciais (`clientId`, `clientSecret`, `webhookSecret`) e fluxo OAuth 2.0 + PKCE `S256` por unidade
- [ ] GESTÃO — Tela de mapeamento de categorias (`stores`) e exportação de produtos/variações (`POST /catalog/products/upsert`) + worker de estoque com margem de segurança (`PATCH /catalog/stock`)
- [ ] GESTÃO — Receptor de webhooks `POST /webhooks/mawi-marketplace` com verificação HMAC-SHA256 + anti-replay + fila idempotente + reconciliador periódico de pedidos ativos
- [ ] GESTÃO — Ações do KDS/pedidos (`accept`, `reject`, `status`), envio automático de `fiscal-key` após emissão NFC-e/NF-e, controle de status da loja e importação do extrato financeiro mensal
- [ ] QA — Testes de integração no Gestão e E2E fluxo 9 em staging conjunto (`F0-OP-04`)

## 9. Decisões aprovadas (dono do produto)
1. **Implementação no repositório do MAWI Gestão**: aprovado — separação estrita (`ADR-001`); contrato encerrado aqui e implementação delegada ao repositório do MAWI Gestão.
2. **Margem de segurança padrão de estoque (`RN-INT-04`)**: aprovado — padrão `0` (desligada), configurável por loja/unidade no painel do Gestão.
3. **Reconciliador periódico de pedidos (`RN-INT-02`)**: aprovado — `GET /api/v1/partners/v1/orders?activeOnly=true` a cada 2 minutos enquanto a unidade estiver aberta, complementar aos webhooks em tempo real.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-16 | 0.1 | Proposta inicial do contrato do Conector MAWI Gestão (`F3-BE-05`, Etapa 16) alinhada à `SPEC-PRT-001` v1.0 | Antigravity |
| 2026-12-16 | 1.0 | Aprovada pelo dono do produto como contrato oficial para implementação no repositório do MAWI Gestão | Antigravity |
