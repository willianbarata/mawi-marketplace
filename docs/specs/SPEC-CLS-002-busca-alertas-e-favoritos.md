# SPEC-CLS-002 — Busca do Desapega, favoritos e alertas de busca salva

Status: **Aprovada · implementada (v1.0)** (dono do produto, 2026-12-16)
Módulo: `search` (coleção `listings` no Typesense) + `listings` (favoritos e alertas de busca salva) + `notifications` + `web` · Fase: F4 — Desapega (Bloco C — Etapa 21, `F4-BE-04`) · Autor: Antigravity · Data: 2026-12-16
Specs relacionadas: [docs/30-classificados.md](../30-classificados.md) (§3), [SPEC-CLS-001](SPEC-CLS-001-ciclo-do-anuncio.md), [SPEC-SRC-001](SPEC-SRC-001-busca-produtos-e-lojas.md), [ADR-003](../adr/ADR-003-motor-de-busca.md), [SPEC-RT-001](SPEC-RT-001-tempo-real-e-push.md)

## 1. Contexto e problema
O Desapega já possui ciclo completo de anúncios (`SPEC-CLS-001`), moderação (`SPEC-TNS-001`) e o motor de busca Typesense já está rodando para produtos e lojas (`SPEC-SRC-001`, `ADR-003`), inclusive com `IListingsSearchSource` preparado em `Listings.Contracts`.

Nesta etapa (`F4-BE-04`), indexamos os anúncios publicados no Typesense para oferecer **busca tolerante a erro de digitação**, **filtros por categoria, preço, estado, atributos dinâmicos e raio de distância (1, 5, 10, 25 km ou cidade)**, **ordenações** (relevância, mais recentes, menor preço, mais perto), além de **favoritos com notificação de redução de preço (`RN-CLS-05`)** e **alertas de busca salva** (push quando surge um anúncio compatível).

## 2. Histórias de usuário
- **US-CLS2-01 (Buscar anúncios com filtros e distância)**: como **comprador**, quero buscar no Desapega com tolerância a erro de digitação, filtrar por categoria, faixa de preço, condição, atributos da categoria (ex.: marca/armazenamento/ano) e distância (1/5/10/25 km ou cidade), e ordenar por relevância, mais recentes, menor preço ou mais perto.
- **US-CLS2-02 (Favoritos com aviso de queda de preço)**: como **comprador**, quero favoritar anúncios interessantes e receber notificação automática quando o anunciante baixar o preço (`RN-CLS-05`).
- **US-CLS2-03 (Alertas de busca salva)**: como **comprador**, quero salvar uma busca (ex.: *"bicicleta aro 29 até R$ 1.200 em Cidade Exemplo"*) e ser avisado por push sempre que um novo anúncio compatível for publicado.

## 3. Regras de negócio
- **RN-CLS2-01 (Índice de anúncios no Typesense)**:
  - Nova coleção `{CollectionPrefix}listings` no `search`, sincronizada via eventos Outbox de `Listings.Contracts` (`ListingPublishedIntegrationEvent`, `ListingUpdatedIntegrationEvent`, `ListingRemovedIntegrationEvent`, `ListingPriceDroppedIntegrationEvent`) e reconstruída em `ISearchReindexer.ReindexAllAsync` (lendo `IListingsSearchSource`).
  - Campos indexados: `id`, `slug`, `title`, `description`, `category_id`, `category_name`, `price_cents`, `previous_price_cents`, `condition`, `accepts_trade`, `city`, `state`, `district`, `location` (`geopoint` aproximado `RN-CLS-06`!), `attribute_pairs` (`string[]` no formato `chave=valor` para facetas/filtros dinâmicos por atributo), `cover_thumb_url`, `published_at` (epoch), `boost_rank` (preparado para a Etapa 22 — `ads`).
  - Anúncios pausados, vendidos, expirados, recusados ou em revisão são removidos imediatamente do índice.
- **RN-CLS2-02 (Filtros e ordenação)**:
  - Filtros suportados em `GET /api/v1/public/search/listings`: `q`, `categoryId`, `city`, `state`, `condition`, `acceptsTrade`, `minPriceCents`, `maxPriceCents`, `attr` (lista repetível `chave:valor`), `lat`, `lng`, `radiusKm` (`1 | 5 | 10 | 25` km).
  - Ordenação (`sort`): `relevance` (padrão), `recent`, `price_asc`, `nearest` (requer `lat`/`lng`).
  - Devolve facetas (`categories`, `conditions`, `attributes`) para a UI filtrar dinamicamente.
- **RN-CLS2-03 (Favoritos e aviso de queda de preço — `RN-CLS-05`)**:
  - `PUT /api/v1/me/listings/favorites/{listingId}` / `DELETE` / `GET /api/v1/me/listings/favorites` (idempotente, isolado por conta).
  - Ao consumir `ListingPriceDroppedIntegrationEvent`, o módulo dispara notificação (`INotificationSender` / `Notifications`) para todas as contas que favoritaram aquele anúncio (respeitando preferência de notificação), registrando `LastNotifiedPriceCents` para evitar duplicidade.
- **RN-CLS2-04 (Alertas de busca salva)**:
  - Cada conta pode salvar até **10 alertas ativos** (`SavedSearchAlert`: `name`, `queryText`, `categoryId`, `city`, `state`, `minPriceCents`, `maxPriceCents`, `condition`, `attributesJson`, `active`).
  - Ao consumir `ListingPublishedIntegrationEvent`, o matcher avalia alertas ativos compatíveis (excluindo o próprio dono do anúncio) e dispara push/notificação ao dono do alerta (com deduplicação por `(AlertId, ListingId)`).

## 4. Critérios de aceite (viram testes)
- **CA-CLS2-01 (Busca tolerante a erro, atributos e distância)**: **Dado** anúncios publicados em diferentes categorias, preços, atributos e bairros, **quando** um visitante busca com erro de digitação (ex.: `"notebuk"`), filtra por atributo (`marca:Lenovo`) ou raio (`5 km`), e ordena por `price_asc` ou `recent`, **então** o Typesense retorna os anúncios corretos e nunca devolve anúncios pausados/vendidos/recusados.
- **CA-CLS2-02 (Favorito recebe aviso de redução de preço — `RN-CLS-05`)**: **Dado** um comprador que favoritou um anúncio de R$ 500, **quando** o anunciante reduz o preço para R$ 400 e a outbox é processada, **então** o comprador recebe notificação de queda de preço no `SimulatedPushOutbox` (e um segundo processamento não duplica).
- **CA-CLS2-03 (Alerta de busca salva dispara ao publicar anúncio compatível)**: **Dado** um comprador com alerta salvo para `"bicicleta"` até R$ 1.200 em Cidade Exemplo, **quando** outro anunciante publica `"Bicicleta aro 29"` por R$ 950 na cidade, **então** o comprador recebe push do alerta (e anúncios acima do teto ou do próprio comprador não disparam).
- **CA-CLS2-04 (Isolamento de favoritos e alertas)**: usuário A não lista nem apaga favoritos ou alertas do usuário B (`404`).

## 5. Fora de escopo desta etapa
- Ordenação/selo de anúncios destacados pagos (Etapa 22 — `SPEC-ADS-001`, que apenas preencherá o campo `boost_rank` já criado aqui).
- Telas mobile de busca/favoritos do Desapega (Etapa 23).

## 6. Desenho técnico
- **`Search`**: adiciona `ListingSearchDocument`, coleção `{prefix}listings`, handlers de eventos de `Listings.Contracts`, endpoint `GET /api/v1/public/search/listings` e inclusão de anúncios em `SearchIndexer.ReindexAllAsync` (atualizando `SearchReindexSummary` com `ListingsIndexed`).
- **`Listings`**: novas tabelas `listings.favorites` (`account_id`, `listing_id`, `created_at`, `last_notified_price_cents`) e `listings.saved_search_alerts` (`id`, `account_id`, `name`, `query_text`, `category_id`, `city`, `state`, `min_price_cents`, `max_price_cents`, `condition`, `attributes_json`, `active`, `created_at`) + `listings.saved_search_matches` (`alert_id`, `listing_id`, `notified_at`) na migração `AddListingFavoritesAndAlerts`.
- **Frontend (`apps/web`)**: evolui `/desapega` com barra de busca tolerante a erro, filtros de preço/condição/atributos/ordenação, botão **Salvar alerta de busca**, botão **Favoritar** em `/desapega/[slug]` e página `/desapega/favoritos` (favoritos + alertas salvos).

## 7. Plano de testes
- Unidade (`Search.UnitTests` + `Listings.UnitTests`): matching de alerta salvo, montagem de filtros de atributos/distância.
- Integração (`ClassifiedsSearchTests`): `CA_CLS2_01..04` contra Typesense + Postgres reais.
- E2E (`e2e/tests/desapega-busca-favoritos.spec.ts`): busca com typo em `/desapega`, filtro de preço, favoritar anúncio e salvar alerta em `/desapega/favoritos`.

## 8. Tarefas
- [x] BE estender `Search` com coleção `listings`, handlers de eventos, `GET /api/v1/public/search/listings` e reindexação
- [x] BE adicionar favoritos, alertas de busca salva, migração `AddListingFavoritesAndAlerts` e dispatch de push (`RN-CLS-05` + novo anúncio)
- [x] BE testes de unidade e integração (`CA_CLS2_01..04`)
- [x] FE regenerar `@mawi-market/api-client`, evoluir `/desapega` + `/desapega/[slug]` e criar `/desapega/favoritos`
- [x] QA E2E `desapega-busca-favoritos.spec.ts`, `dotnet test` e `turbo run lint typecheck test`
- [x] DOCS fechar `SPEC-CLS-002`, `docs/specs/README.md` e `docs/90-roadmap-checklists.md` (`F4-BE-04`)

## 9. Decisões fechadas (aprovadas pelo dono do produto em 2026-12-16)
1. **Limite de alertas salvos por conta**: até **10 alertas ativos** por conta (`SavedSearchAlert.MaxActivePerAccount`).
2. **Filtro de distância no Desapega**: raios padrão (**1, 5, 10, 25 km** ou cidade inteira) sobre a coordenada aproximada (`RN-CLS-06`).
3. **Notificação de queda de preço (`RN-CLS-05`)**: disparada em qualquer redução de preço com deduplicação por `LastNotifiedPriceCents`.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-16 | 0.1 | Proposta inicial de busca do Desapega, favoritos e alertas (`F4-BE-04`, Etapa 21) | Antigravity |
| 2026-12-16 | 1.0 | Implementação concluída e verificada (`Search` coleção `listings`, `Listings` favoritos + alertas + migração `AddListingFavoritesAndAlerts`, `Listings.UnitTests` 8/8, `Search.UnitTests` 5/5, `ArchitectureTests` 58/58, `ClassifiedsSearchTests` 4/4, `turbo` 39/39, E2E `desapega-busca-favoritos.spec.ts` 1/1) | Antigravity |
