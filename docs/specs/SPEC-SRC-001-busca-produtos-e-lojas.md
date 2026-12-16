# SPEC-SRC-001 — Módulo `search`: índice de produtos e lojas com facetas e distância

Status: **Aprovada · implementada (v1.0)** (dono do produto, 2026-12-15)
Módulo: `search` (com contratos/eventos em `catalog`, `sellers`, `geo`, `reviews` e página `/busca` em `web`) · Fase: F3 (Bloco B — Etapa 14, `F3-BE-03`) · Autor: Antigravity · Data: 2026-12-15
Specs relacionadas: [ADR-003](../adr/ADR-003-motor-de-busca.md) (Aceita — Typesense), [SPEC-CAT-002](SPEC-CAT-002-catalogo-varejo.md), [SPEC-SEL-001](SPEC-SEL-001-cadastro-de-loja.md), [SPEC-GEO-001](SPEC-GEO-001-cidades-enderecos-areas.md), [docs/31 §2](../31-marketplace-lojas.md), [docs/20 §20.3](../20-nucleo.md), [docs/60 §3](../60-testes-qualidade.md)

## 1. Contexto e problema
Com o catálogo de varejo (`SPEC-CAT-002`), o carrinho multi-loja (`SPEC-MKT-001`) e o fluxo de devoluções (`SPEC-MKT-002`) entregues, o consumidor ainda não consegue **buscar produtos e lojas por texto (com tolerância a erros de digitação), filtrar por categoria/marca/preço/estoque/entrega hoje e ordenar por distância ou relevância**.

Pelo [ADR-003](../adr/ADR-003-motor-de-busca.md) (aceito), a busca é isolada num módulo dedicado (`search`) com a porta `ISearchIndex`, usando **Typesense** (`typesense/typesense:27.1`, já configurado no `infra/docker-compose.yml` na porta `8108`), alimentado por eventos de domínio via Outbox e com comando de reindexação completa a partir do PostgreSQL.

Atores envolvidos (`docs/01`):
- **A01 (Consumidor / Visitante)**: busca produtos e lojas no site e no app, aplica filtros (facetas e distância) e usa sugestões de autocompletar.
- **A03 (Lojista)**: publica/atualiza produtos ou estoque e vê seu catálogo refletido na busca automaticamente.
- **A07 (Operação MAWI)**: aciona reindexação completa quando necessário (via CLI ou endpoint administrativo autenticado).

## 2. Histórias de usuário
- **US-SRC-01 (Busca tolerante a erro)**: como **consumidor**, quero digitar `"ventiladr"` ou `"garafa termica"` e encontrar `"Ventilador de mesa 30 cm"` e `"Garrafa térmica 1 L"` com destaque e tempo de resposta abaixo de 300 ms.
- **US-SRC-02 (Facetas e filtros)**: como **consumidor**, quero filtrar produtos por categoria, marca, faixa de preço, disponibilidade em estoque e entrega hoje, vendo as contagens por faceta.
- **US-SRC-03 (Distância e raio)**: como **consumidor**, quero informar minha localização (`lat`/`lng`) e raio máximo (`radiusKm`) para ver apenas produtos/lojas próximos ordenados por distância.
- **US-SRC-04 (Autocompletar)**: como **consumidor**, quero receber sugestões rápidas de produtos e lojas enquanto digito na barra de busca.
- **US-SRC-05 (Sincronização e reindexação)**: como **operação**, quero que publicações/alterações de produtos e lojas sincronizem automaticamente via Outbox e que exista um comando idempotente de reconstrução total do índice a partir do PostgreSQL.

## 3. Regras de negócio
- **RN-SRC-01 (Porta desacoplada — ADR-003)**: toda interação com o motor de busca passa pela interface `ISearchIndex` em `Search.Application`; nenhum módulo fora de `Search.Infrastructure` conhece Typesense.
- **RN-SRC-02 (Somente visíveis)**: apenas lojas com status `Approved` (em cidade aberta) e produtos com status `Published` aparecem no índice. Produtos rascunho/arquivados ou de lojas suspensas são removidos do índice imediatamente ao receber o evento ou na reindexação.
- **RN-SRC-03 (Produtos esgotados visíveis — `RN-MKT-01`)**: produtos publicados sem estoque entram no índice com `inStock = false` (continuam encontráveis para o "avise-me"), mas o consumidor pode marcar `inStockOnly = true` para ocultá-los.
- **RN-SRC-04 (Preço efetivo)**: o documento indexado armazena `priceCents` (menor preço efetivo vigente entre as variações ativas, considerando promoção dentro da janela), `originalPriceCents` e `hasPromo`.
- **RN-SRC-05 (Privacidade de localização — `RN-GEO-02`)**: o índice guarda a coordenada da **loja** (ponto de origem da área de entrega configurado em `geo`) para filtro e ordenação por distância, retornando distância arredondada em km (`distanceKm`) e bairro/cidade.
- **RN-SRC-06 (Consistência eventual + reconstrução completa)**: mutações em `catalog` e `sellers` publicam eventos no Outbox consumidos pelo módulo `search`. O comando CLI `reindex-search` e `POST /api/v1/admin/search/reindex` recriam/sincronizam integralmente as coleções a partir do PostgreSQL de forma idempotente (com swap ou limpeza de documentos órfãos).
- **RN-SRC-07 (Isolamento em testes)**: o prefixo das coleções é configurável (`Search:CollectionPrefix`, padrão `mawi_`), permitindo que testes de integração rodem contra o Typesense real com coleções isoladas sem contaminar dados de desenvolvimento.

## 4. Critérios de aceite
- **CA-SRC-01 (Tolerância a erro de digitação)**: **Dado** o produto `"Ventilador de mesa 30 cm"` publicado e indexado, **quando** o consumidor busca `q=ventiladr`, **então** o produto aparece nos resultados com preço efetivo e dados da loja.
- **CA-SRC-02 (Facetas e filtros combinados)**: **Dado** produtos de categorias, marcas, preços e estoques distintos, **quando** o consumidor filtra por categoria, faixa de preço e `inStockOnly=true`, **então** apenas os produtos compatíveis são retornados e as facetas refletem as contagens corretas.
- **CA-SRC-03 (Filtro e ordenação por distância)**: **Dado** duas lojas a 1 km e 15 km da coordenada informada, **quando** o consumidor busca com `lat`/`lng` e `radiusKm=5`, **então** apenas a loja/produtos dentro de 5 km aparecem, com `distanceKm` preenchido e ordenáveis por distância.
- **CA-SRC-04 (Sincronização via Outbox e remoção ao despublicar)**: **Dado** um produto publicado que aparece na busca, **quando** a loja o despublica (ou fica sem estoque / muda preço), **então** ao processar o Outbox a busca reflete a remoção (ou atualização de estoque/preço).
- **CA-SRC-05 (Reindexação completa)**: **Dado** o índice vazio ou defasado, **quando** um operador com `search.reindex` chama `POST /api/v1/admin/search/reindex`, **então** todas as lojas aprovadas e produtos publicados no PostgreSQL são indexados e retornáveis imediatamente.
- **CA-SRC-06 (Performance — `docs/60 §3`)**: script de carga `e2e/load/search-load.mjs` com **500 usuários simultâneos** buscando em `GET /api/v1/public/search/products` atinge **p95 < 300 ms** com 0 erros.

## 5. Fora de escopo
- Busca de anúncios do Desapega (`listings`, entra na F4 Etapa 18–21 reutilizando `ISearchIndex`).
- Alertas de busca salva e ordenação por destaque pago (`ads`, F4).
- Página pública de detalhe do produto com SEO `Product` e aba Lojas completa no app mobile (entram na Etapa 17).

## 6. Desenho técnico

### 6.1 Novos módulos e contratos
Novo módulo `Search` em `backend/src/Modules/Search/`:
- `Mawi.Market.Modules.Search.Domain`: modelos de documento de busca (`ProductSearchDocument`, `StoreSearchDocument`), filtros (`ProductSearchQuery`, `StoreSearchQuery`), resultados e facetas (`SearchFacetBucket`, `SearchResult<T>`).
- `Mawi.Market.Modules.Search.Contracts`: `SearchModuleInfo` (`Code = "search"`), `SearchPermissions` (`Reindex = "search.reindex"`), `ISearchReindexer` (usado pelo CLI `reindex-search` e `DemoData`).
- `Mawi.Market.Modules.Search.Application`:
  - Porta `ISearchIndex` (ensure collections, upsert/delete product & store, bulk import, search products, search stores, suggest).
  - `SearchProductsQuery`, `SearchStoresQuery`, `SearchSuggestQuery`.
  - `ReindexSearchCommand` (orquestra leitura de snapshots via contratos dos módulos `catalog`, `sellers`, `geo`, `taxonomy`, `reviews` e reindexa em lote).
  - Handlers de eventos de integração (`ProductSearchChangedIntegrationEvent`, `SellerSearchChangedIntegrationEvent`) para sincronização incremental via Outbox.
- `Mawi.Market.Modules.Search.Infrastructure`:
  - `TypesenseSearchIndex` (cliente HTTP nativo com `HttpClient` + `System.Text.Json`, zero pacotes NuGet novos, zero risco de licença; usa API REST oficial do Typesense v27: `/collections`, `/documents/import`, `/documents/search`).
  - `SearchModule : IModule` (registra `SearchOptions`, `HttpClient` do Typesense, `ISearchIndex`, `ISearchReindexer`, handlers e endpoints).

Contratos aditivos nos módulos existentes (respeitando `ArchitectureTests`: `Search` só referencia `.Contracts`!):
- `Catalog.Contracts`: `ProductSearchChangedIntegrationEvent(Guid ProductId, Guid SellerId, bool Deleted)` + `ICatalogSearchSource` (`GetProductSnapshotAsync(Guid productId)`, `ListPublishedProductsAsync()`).
- `Sellers.Contracts`: `SellerSearchChangedIntegrationEvent(Guid SellerId)` + `ISellerSearchSource` (`GetSellerSnapshotAsync(Guid sellerId)`, `ListApprovedSellersAsync()`).
- `Geo.Contracts`: `IGeoSearchSource` (`ListSellerOriginsAsync()` → dicionário `SellerId -> (Lat, Lng, HasDeliveryZone)`).
- `Reviews.Contracts`: `IReviewsSearchSource` (`ListStoreRatingsAsync()` → dicionário `SellerId -> (Average, Count)`).

### 6.2 API
| Método | Rota | Permissão | Módulo | Resposta |
|---|---|---|---|---|
| `GET` | `/api/v1/public/search/products` | público | `search` | `200 ProductSearchResponseDto` |
| `GET` | `/api/v1/public/search/stores` | público | `search` | `200 StoreSearchResponseDto` |
| `GET` | `/api/v1/public/search/suggest` | público | `search` | `200 SearchSuggestDto` |
| `POST` | `/api/v1/admin/search/reindex` | `search.reindex` | `search` | `200 ReindexResultDto` |

### 6.3 CLI e Demo
- `backend/src/Host/Mawi.Market.Api/Program.cs`: suportar comando `reindex-search` (`dotnet run -- reindex-search`).
- `DemoData.SeedAsync`: invocar `ISearchReindexer.ReindexAllAsync` ao final do `seed-demo` para o ambiente local já nascer indexado.

### 6.4 Frontend
Todas as strings em `packages/i18n/src/pt-BR.ts`, cores via `@mawi-market/tokens`:
- **Site (`apps/web`)**:
  - Campo/botão de busca no `WebHeader` (`WebSession.tsx`) direcionando para `/busca?q=...`.
  - Nova página `/busca` (`apps/web/src/app/busca/page.tsx`): campo de busca com sugestões (`suggest`), abas **Produtos** e **Lojas**, filtros por faceta (categoria, marca, somente em estoque, entrega hoje) e ordenação (relevância, menor preço, maior preço, melhor avaliação), exibindo os resultados com link para `/lojas/[slug]`.

### 6.5 Segurança e LGPD
- Endpoints `/api/v1/public/search/*` retornam apenas dados públicos de lojas aprovadas e produtos publicados (sem dados pessoais de clientes ou membros).
- `POST /api/v1/admin/search/reindex` exige permissão explícita `search.reindex`.
- `Search` não possui tabelas próprias no PostgreSQL (o índice é 100% derivado e reconstruível do banco).

### 6.6 Observabilidade
- Logs estruturados na reindexação (`productsIndexed`, `storesIndexed`, `durationMs`), falhas de conexão ao Typesense (tratadas com erro claro sem derrubar a API) e sincronização de eventos.

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| RN-SRC-01/04 | Unidade (`Search.UnitTests`) | Filtros, normalização de query, cálculo de `distanceKm` e construção de filtro Typesense |
| CA-SRC-01 | Integração (`SearchTests`) | `CA_SRC_01_Busca_por_texto_com_erro_de_digitacao_encontra_produto` |
| CA-SRC-02 | Integração (`SearchTests`) | `CA_SRC_02_Facetas_e_filtros_de_categoria_preco_e_estoque` |
| CA-SRC-03 | Integração (`SearchTests`) | `CA_SRC_03_Filtro_e_ordenacao_por_distancia_em_km` |
| CA-SRC-04 | Integração (`SearchTests`) | `CA_SRC_04_Sincronizacao_por_eventos_atualiza_e_remove_produto_despublicado` |
| CA-SRC-05 | Integração (`SearchTests`) | `CA_SRC_05_Reindexacao_completa_exige_permissao_e_reconstroi_indice` |
| CA-SRC-06 | Carga (`e2e/load/search-load.mjs`) | 500 usuários simultâneos buscando em `/api/v1/public/search/products` com `p95 < 300 ms` e 0 erros |
| Web E2E | E2E Playwright (`e2e/tests/busca.spec.ts`) | Visitante busca `"ventiladr"` em `/busca`, aplica filtro de categoria/estoque e navega até a loja |

## 8. Tarefas
- [x] BE contratos de snapshot e eventos (`Catalog.Contracts`, `Sellers.Contracts`, `Geo.Contracts`, `Reviews.Contracts`) + implementações nos respectivos módulos
- [x] BE novo módulo `Search` (`Domain`, `Contracts`, `Application`, `Infrastructure` com `TypesenseSearchIndex` via `HttpClient` + `PublicCache.Short` + `SocketsHttpHandler`), registro no `ModuleCatalog` / `Mawi.Market.sln`, CLI `reindex-search` e hook no `DemoData`
- [x] BE `Search.UnitTests` (4/4) + `SearchTests` (`CA_SRC_01..05` contra Typesense 27.1 real com prefixo isolado) + `ArchitectureTests` (46/46) + `SellerIsolationTests`
- [x] FE regenerar `@mawi-market/api-client` (281 arquivos), adicionar chaves `pt-BR` em `@mawi-market/i18n`, criar `/busca` e link de busca no `WebHeader` (`apps/web`)
- [x] QA script de carga `e2e/load/search-load.mjs` (500 usuários simultâneos, 6.008 req, 0 erros, `p50 4,2 ms`, `p95 41,5 ms` < 300 ms), E2E `e2e/tests/busca.spec.ts` (1 passed), `dotnet test` (160/160 integração, 46/46 arquitetura) e `turbo run lint typecheck test` (39/39)
- [x] DOCS fechar `SPEC-SRC-001`, `docs/specs/README.md` e `docs/90-roadmap-checklists.md` (`F3-BE-03`)

## 9. Decisões aprovadas (dono do produto)
1. **Cliente HTTP nativo para Typesense**: aprovado — `TypesenseSearchIndex` implementado direto sobre a API REST do Typesense v27 com `HttpClient` + `System.Text.Json`, sem novos pacotes NuGet.
2. **Escopo da busca nesta etapa**: aprovado — produtos de varejo e lojas aprovadas (anúncios do Desapega entram na F4 reutilizando `ISearchIndex`).
3. **Produtos esgotados na busca (`RN-MKT-01`)**: aprovado — visíveis por padrão (`inStock: false`) com filtro opcional `inStockOnly=true`.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial para aprovação do dono do produto (após aceite do ADR-003) | Antigravity |
| 2026-12-15 | 1.0 | Implementação completa (novo módulo `search` + `TypesenseSearchIndex` + `PublicCache.Short`, sincronização Outbox em `catalog`/`sellers`, CLI `reindex-search`, `/busca` em `apps/web`, `Search.UnitTests`, `SearchTests`, E2E `busca.spec.ts` e carga 500 usuários p95 41,5 ms) | Antigravity |
