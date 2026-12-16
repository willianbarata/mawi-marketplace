# SPEC-CLS-001 — Módulo `listings`: ciclo do anúncio no Desapega

Status: **Aprovada · implementada (v1.0)** (dono do produto, 2026-12-16)
Módulo: `listings` (com árvore inicial `classifieds` em `taxonomy`, consulta de CPF em `identity` e telas iniciais em `web`) · Fase: F4 — Desapega (Bloco C — Etapa 18, `F4-BE-01`) · Autor: Antigravity · Data: 2026-12-16
Specs relacionadas: [docs/30-classificados.md](../30-classificados.md) (§1–2), [docs/20-nucleo.md](../20-nucleo.md) (§20.2 V0/V1 e §20.3 `RN-GEO-02`), [docs/03-regulatorio.md](../03-regulatorio.md) (§5.6), [SPEC-TAX-001](SPEC-TAX-001-categorias.md), [SPEC-GEO-001](SPEC-GEO-001-cidades-enderecos-areas.md), [SPEC-IDN-001](SPEC-IDN-001-login-e-conta.md), [SPEC-AUD-001](SPEC-AUD-001-auditoria-e-registros-de-acesso.md)

## 1. Contexto e problema
Com os blocos F2 (Entrega) e F3 (Lojas) concluídos, iniciamos o **Bloco C — F4 Desapega (M2)**. O Desapega permite que pessoas físicas (níveis V0/V1) e anunciantes locais publiquem produtos e serviços usados ou novos em poucos segundos, com atributos estruturados por categoria, fotos otimizadas sem EXIF, validade de 60 dias, limites por nível e proteção contra duplicatas e itens proibidos.

Atores envolvidos (`docs/01`):
- **A01 / A02 (Consumidor / Anunciante PF — V0 ou V1)**: cria rascunhos, envia até 10 fotos, preenche atributos da categoria, publica, pausa, edita preço, renova uma vez grátis ou marca como vendido.
- **Visitante / Comprador**: visualiza anúncios publicados vendo apenas bairro, cidade/UF e distância aproximada (nunca o endereço exato).
- **A07 (Operação MAWI)**: gerencia a árvore de categorias `classifieds` e regras de proibidos no Backoffice (já existente em `taxonomy`).

## 2. Histórias de usuário
- **US-CLS-01 (Criar e publicar anúncio)**: como **anunciante**, quero criar um anúncio em uma categoria do Desapega, enviar até 10 fotos, preencher os atributos obrigatórios e publicar em segundos.
- **US-CLS-02 (Gerenciar ciclo de vida)**: como **anunciante**, quero pausar, reativar, editar preço, marcar como vendido ou remover meus anúncios, e renovar gratuitamente uma vez quando perto de expirar em 60 dias.
- **US-CLS-03 (Proteção contra abuso e duplicatas)**: como **plataforma**, quero bloquear categorias proibidas (`docs/03 §5.6`), limitar a quantidade de anúncios ativos por categoria conforme o nível V0/V1 e recusar anúncios duplicados do mesmo anunciante (mesma foto ou título quase idêntico).
- **US-CLS-04 (Privacidade de localização)**: como **anunciante**, quero que meu anúncio exiba apenas bairro e cidade (e nunca minha rua ou coordenada exata), preservando minha privacidade (`RN-GEO-02`).

## 3. Regras de negócio
- **RN-CLS-01 (Fotos otimizadas sem EXIF)**: até **10 fotos** por anúncio; a primeira é a capa (reordenável). O upload passa por `IImageProcessor` (SkiaSharp, remove metadados EXIF, gera imagem otimizada + miniatura 400 px) e grava em `IFileStorage` sob `public/listings/{ownerId}/{listingId}/...`. Armazena o SHA-256 dos bytes normalizados para detecção de duplicatas.
- **RN-CLS-02 (Validade de 60 dias e renovação)**:
  - Ao publicar, `ExpiresAt = PublishedAt + 60 dias`.
  - Rotina diária (`ProcessListingExpirationsCommand` / `ListingExpirationJob`): 3 dias antes do vencimento emite `ListingExpiringSoonIntegrationEvent` (uma única vez por ciclo); após `ExpiresAt`, muda o status para `Expired`.
  - O anunciante pode **renovar grátis 1 vez** (`RenewCount == 0`, quando `Published` a ≤ 7 dias de expirar ou quando `Expired`), estendendo +60 dias e incrementando `RenewCount = 1`. Uma segunda tentativa de renovação gratuita falha com `409 listings.free_renewal_exhausted` (próxima renovação exigirá destaque "subir" na Etapa 22).
- **RN-CLS-03 (Limites por nível V0/V1 e categoria)**:
  - **V0** (conta ativa com telefone verificado): até **3 anúncios ativos** (`Published` / `UnderReview` / `Paused`) por categoria raiz e **10 ativos no total**.
  - **V1** (conta com CPF válido cadastrado — critério transitório até KYC com selfie do `ADR-005`): até **10 anúncios ativos** por categoria raiz e **30 ativos no total**.
  - Valores configuráveis em `ListingsOptions`; exceder o limite retorna `409 listings.active_limit_reached`.
- **RN-CLS-04 (Detecção de duplicatas)**: ao publicar (ou reenviar após edição), o anúncio é recusado com `409 listings.duplicate_detected` se o mesmo anunciante já tiver outro anúncio ativo (`Published`, `UnderReview` ou `Paused`) com:
  - qualquer foto com o mesmo hash SHA-256 (`ContentHash`), **ou**
  - mesma categoria e título normalizado igual ou com similaridade de tokens Jaccard **≥ 0,85**.
- **RN-CLS-05 (Edição de preço, título e fotos)**:
  - Reduzir o preço de um anúncio `Published` guarda `PreviousPriceCents` e publica `ListingPriceDroppedIntegrationEvent` (para avisar quem favoritou na Etapa 21).
  - Editar o **título** ou adicionar/substituir **fotos** de um anúncio `Published` envia o anúncio de volta pela etapa `UnderReview` (reaplicando `IListingModerationGate` e checagem de duplicatas/proibidos).
- **RN-CLS-06 (Privacidade de localização — `RN-GEO-02`)**: o anúncio exige cidade atendida (`ICityDirectory`), bairro (`District`) e aceita coordenada opcional (armazenada **arredondada** para 2 casas decimais ≈ 1,1 km, nunca o endereço de rua). A resposta pública exibe apenas `district`, `city`, `state` e distância aproximada arredondada.
- **RN-CLS-07 (Itens proibidos e atributos obrigatórios — `docs/03 §5.6`)**:
  - Apenas categorias da vertical `classifieds` (não ocultas) são aceitas.
  - Categorias com `Rules.Prohibited == true` são recusadas com `422 listings.category_prohibited`.
  - Todos os atributos obrigatórios (`Required == true`) definidos na categoria pela `taxonomy` devem estar preenchidos e válidos antes de publicar.
- **RN-CLS-ISO (Isolamento por anunciante)**: todo endpoint `/api/v1/me/listings/*` valida `listing.OwnerAccountId == currentUser.UserId`. Outro usuário nunca visualiza rascunhos/pausados nem altera anúncios alheios (`404 listings.not_found`).

## 4. Critérios de aceite (viram testes)
- **CA-CLS-01 (Ciclo completo do anúncio e atributos)**: **Dado** uma conta autenticada e uma categoria `classifieds` com atributos obrigatórios, **quando** cria rascunho, envia foto, preenche atributos, publica, pausa, reativa e marca como vendido, **então** todas as transições válidas funcionam, atributos faltantes impedem publicação (`400`) e o anúncio vendido sai da listagem pública.
- **CA-CLS-02 (Fotos — limite 10, capa e remoção de EXIF — `RN-CLS-01`)**: **Dado** um anúncio em rascunho, **quando** envia fotos válidas, **então** a primeira vira capa (com reordenação suportada), a 11ª foto é recusada (`422 listings.photos_limit`), arquivo inválido é recusado e os bytes salvos no storage não contêm metadados EXIF.
- **CA-CLS-03 (Validade de 60 dias, aviso 3 dias antes e renovação grátis única — `RN-CLS-02`)**: **Dado** um anúncio publicado com `ExpiresAt` em 60 dias, **quando** o relógio avança para 3 dias antes, **então** o job emite `ListingExpiringSoonIntegrationEvent`; **quando** passa de 60 dias, muda para `Expired`; **quando** o anunciante renova pela 1ª vez, volta para `Published` por +60 dias; **quando** tenta renovar grátis uma 2ª vez, recebe `409 listings.free_renewal_exhausted`.
- **CA-CLS-04 (Limites V0/V1 por categoria — `RN-CLS-03`)**: **Dado** uma conta V0 (sem CPF) com 3 anúncios ativos na mesma categoria, **quando** tenta publicar o 4º na mesma categoria, **então** recebe `409 listings.active_limit_reached`; **quando** cadastra CPF válido (V1), consegue publicar o 4º anúncio.
- **CA-CLS-05 (Detecção de duplicatas por hash de foto e texto parecido — `RN-CLS-04`)**: **Dado** um anúncio ativo do usuário A, **quando** o mesmo usuário A tenta publicar outro anúncio com a mesma foto (mesmo hash) ou título com similaridade ≥ 0,85 na mesma categoria, **então** recebe `409 listings.duplicate_detected`; outro usuário B publicando texto parecido não é bloqueado.
- **CA-CLS-06 (Redução de preço e reanálise ao editar título/foto — `RN-CLS-05`)**: **Dado** um anúncio `Published` por R$ 500,00, **quando** o anunciante reduz o preço para R$ 420,00, **então** `PreviousPriceCents = 50000` e `ListingPriceDroppedIntegrationEvent` é publicado no Outbox; **quando** edita o título para um termo/duplicata inválida, o anúncio passa novamente pela verificação `UnderReview` e é recusado.
- **CA-CLS-07 (Privacidade de localização, proibidos e isolamento — `RN-CLS-06/07`)**: **Dado** um anúncio publicado em bairro/cidade com coordenada informada, **quando** um visitante consulta `GET /api/v1/public/listings/{slug}`, **então** vê apenas bairro, cidade/UF e coordenada arredondada (~1 km), nunca endereço exato; categorias proibidas são recusadas (`422`); usuário B tentando editar/excluir anúncio do usuário A recebe `404`.

## 5. Fora do escopo (entra nas etapas seguintes do Bloco C)
- Fila humana de moderação, lista versionada de palavras proibidas, detector de preço absurdo e denúncias (`trust`, **Etapa 19 — `SPEC-TNS-001`** — esta etapa já deixa a porta `IListingModerationGate` pronta para plugar).
- Chat entre comprador e vendedor e propostas de preço (`chat`, **Etapa 20 — `SPEC-CHT-001`**).
- Indexação de anúncios no Typesense, alertas de busca salva e favoritos (**Etapa 21 — `SPEC-CLS-002`**).
- Destaques pagos ("subir", destaque na categoria, vitrine, plano profissional — **Etapa 22**, depende do `ADR-005`).
- Telas completas do Desapega no app mobile (câmera/chat), SEO avançado de categoria+cidade e filas no Backoffice (**Etapa 23**).

## 6. Plano técnico

### 6.1 Domínio (`Mawi.Market.Modules.Listings.Domain`)
Agregado `Listing` (dono: `OwnerAccountId`, não é `IOwnedBySeller` porque pertence à conta PF/usuário):
- Campos: `Id`, `OwnerAccountId`, `CategoryId`, `RootCategoryId`, `Title`, `Slug` (único, com sufixo curto do Id), `Description`, `PriceCents` (`long?` — opcional para categorias de serviço/a combinar), `PreviousPriceCents` (`long?`), `Condition` (`New`, `LikeNew`, `Used`, `ForParts`, `NotApplicable`), `AcceptsTrade` (`bool`), `Attributes` (jsonb `Dictionary<string, string>`), `City`, `State`, `District`, `ApproxLatitude` (`double?`, arredondada para 2 casas), `ApproxLongitude` (`double?`, arredondada para 2 casas), `Status` (`Draft`, `UnderReview`, `Published`, `Paused`, `Sold`, `Expired`, `Rejected`, `Removed`), `RejectionReason`, `Photos` (jsonb `List<ListingPhoto>` com `Id`, `Key`, `ThumbKey`, `ContentHash`, `Position`), `PublishedAt`, `ExpiresAt`, `ExpiringNotifiedAt`, `RenewCount`, `SoldToAccountId`, `CreatedAt`, `UpdatedAt`.
- Utilitário puro `ListingTextSimilarity`: normalização (lowercase, sem acentos, só alfanumérico) + similaridade Jaccard de tokens (≥ 0,85 = duplicata).
- Value object / helper `ApproximateCoords.Round(double lat, double lng)` → `Math.Round(val, 2)` (`RN-CLS-06` / `RN-GEO-02`).

### 6.2 Contratos e integrações entre módulos
- **`Listings.Contracts`**:
  - `ListingsModuleInfo` (`Code = "listings"`, `Schema = "listings"`).
  - `IListingModerationGate`: `EvaluateAsync(ListingModerationInput, CancellationToken)` → `Approved | PendingReview(reason) | Rejected(reason)` (implementação padrão em `Listings.Infrastructure` aprova após regras locais; na Etapa 19 `trust` substituirá/decorará essa porta).
  - `IListingsSearchSource`: snapshot somente-leitura pronto para a Etapa 21 (`search`).
  - Eventos de integração (Outbox): `ListingPublishedIntegrationEvent`, `ListingUpdatedIntegrationEvent`, `ListingRemovedIntegrationEvent`, `ListingPriceDroppedIntegrationEvent`, `ListingExpiringSoonIntegrationEvent`.
- **`Identity.Contracts`** (aditivo):
  - Adicionar `Task<bool> HasValidCpfAsync(Guid accountId, CancellationToken ct)` em `IAccountDirectory` (usado para distinguir V0 vs V1 sem vazar o CPF!).
- **`Taxonomy.Infrastructure`** (aditivo):
  - `ClassifiedsTree.EnsureAsync`: cria a árvore inicial da vertical `classifieds` (`docs/30 §1`) com atributos tipados por categoria (ex.: Veículos: marca/modelo/ano/km/combustível; Celulares: marca/modelo/armazenamento/estado; Imóveis: finalidade/quartos/área; etc.) + categoria raiz proibida de exemplo ("Armas e munições", `Prohibited = true`).
- **`Listings` implementa `ICategoryUsage`** (`Taxonomy.Contracts`): protege categorias com anúncios contra exclusão física (`RN-TAX-05`).

### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| `GET` | `/api/v1/public/listings` | público | `listings` | — | `200 PagedResult<PublicListingCardDto>` (filtros: `city`, `state`, `categoryId`, `page`, `pageSize`) |
| `GET` | `/api/v1/public/listings/{slug}` | público | `listings` | — | `200 PublicListingDetailDto` |
| `GET` | `/api/v1/me/listings` | autenticado | `listings` | — | `200 List<MyListingDto>` |
| `GET` | `/api/v1/me/listings/{id}` | autenticado (dono) | `listings` | — | `200 MyListingDto` |
| `POST` | `/api/v1/me/listings` | autenticado | `listings` | — | `201 MyListingDto` (cria em `Draft`) |
| `PUT` | `/api/v1/me/listings/{id}` | autenticado (dono) | `listings` | — | `200 MyListingDto` (aplica `RN-CLS-05`) |
| `POST` | `/api/v1/me/listings/{id}/photos` | autenticado (dono) | `listings` | — | `200 MyListingDto` (multipart, máx 10, sem EXIF) |
| `DELETE` | `/api/v1/me/listings/{id}/photos/{photoId}` | autenticado (dono) | `listings` | — | `200 MyListingDto` |
| `PUT` | `/api/v1/me/listings/{id}/photos/order` | autenticado (dono) | `listings` | — | `200 MyListingDto` |
| `POST` | `/api/v1/me/listings/{id}/publish` | autenticado (dono) | `listings` | — | `200 MyListingDto` (valida V0/V1, duplicata, proibidos, atributos) |
| `POST` | `/api/v1/me/listings/{id}/pause` | autenticado (dono) | `listings` | — | `200 MyListingDto` |
| `POST` | `/api/v1/me/listings/{id}/resume` | autenticado (dono) | `listings` | — | `200 MyListingDto` |
| `POST` | `/api/v1/me/listings/{id}/renew` | autenticado (dono) | `listings` | — | `200 MyListingDto` (`RN-CLS-02`, 1x grátis) |
| `POST` | `/api/v1/me/listings/{id}/mark-sold` | autenticado (dono) | `listings` | — | `200 MyListingDto` |
| `DELETE` | `/api/v1/me/listings/{id}` | autenticado (dono) | `listings` | — | `204` (marca `Removed` e limpa fotos do storage) |
| `POST` | `/api/v1/admin/listings/process-expirations` | `PlatformAdmin` | `listings` | — | `200 ListingExpirationsResultDto` (para rotina/testes) |

### 6.4 Banco
Novo `ListingsDbContext` no schema `listings`:
- `listings.listings`: PK `id`, `slug` único, índices em `(owner_account_id, status)`, `(status, city, state, published_at desc)`, `(status, expires_at)`, `(category_id, status)`, `photos` e `attributes` em `jsonb`.

### 6.5 Frontend (escopo inicial desta etapa; telas mobile completas na Etapa 23)
Strings em `packages/i18n/src/pt-BR.ts`, cores via `@mawi-market/tokens`:
- **Site (`apps/web`)**:
  - Link **Desapega** no `WebHeader` (`WebSession.tsx`).
  - `/desapega`: vitrine pública de anúncios ativos com filtro por categoria e botão **Anunciar**.
  - `/desapega/novo` e `/meus-anuncios`: criar/editar rascunho, preencher atributos dinâmicos da categoria, upload de fotos, publicar, pausar, renovar e marcar como vendido.
  - `/desapega/[slug]`: detalhe público do anúncio (fotos, atributos, preço anterior riscado se reduziu, apenas bairro e cidade).

### 6.6 Segurança e LGPD
- EXIF removido no servidor antes de gravar qualquer foto (`IImageProcessor`).
- Coordenadas exatas jamais são gravadas nem devolvidas em rotas públicas (`RN-CLS-06` / `RN-GEO-02`).
- Dados de contato (telefone/e-mail/CPF) do anunciante **nunca** são expostos na listagem ou detalhe público (contato acontece pelo `chat` na Etapa 20).
- Auditoria (`IAuditTrail`) para publicação, remoção e expiração/recusa.

### 6.7 Observabilidade
- Logs estruturados em criação, publicação, bloqueio por duplicata/limite/proibido, redução de preço e rotina de expiração.

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| RN-CLS-01..06 | Unidade (`Listings.UnitTests`) | Transições de estado, similaridade de título (`Jaccard >= 0,85`), arredondamento de coordenadas, janela de 60 dias e 1 renovação grátis |
| CA-CLS-01 | Integração (`ListingsTests`) | `CA_CLS_01_Ciclo_completo_do_anuncio_e_validacao_de_atributos` |
| CA-CLS-02 | Integração (`ListingsTests`) | `CA_CLS_02_Upload_ate_10_fotos_capa_reordenacao_e_remocao_EXIF` |
| CA-CLS-03 | Integração (`ListingsTests`) | `CA_CLS_03_Validade_60_dias_aviso_3_dias_antes_e_renovacao_gratis_unica` |
| CA-CLS-04 | Integração (`ListingsTests`) | `CA_CLS_04_Limites_por_nivel_V0_e_V1_por_categoria` |
| CA-CLS-05 | Integração (`ListingsTests`) | `CA_CLS_05_Recusa_duplicata_por_hash_de_foto_e_titulo_parecido_do_mesmo_anunciante` |
| CA-CLS-06 | Integração (`ListingsTests`) | `CA_CLS_06_Reducao_de_preco_emite_evento_e_edicao_de_titulo_reavalia_anuncio` |
| CA-CLS-07 | Integração (`ListingsTests`) | `CA_CLS_07_Privacidade_bairro_cidade_categoria_proibida_e_isolamento_entre_anunciantes` |
| Arquitetura | Arquitetura (`ArchitectureTests`) | `Listings` só referencia `*.Contracts`, domínio puro, handlers internos e selados |
| E2E | E2E Playwright (`e2e/tests/desapega-anuncio.spec.ts`) | Anunciante cria rascunho em `/desapega/novo`, envia foto, publica, reduz preço, vê na vitrine `/desapega` só com bairro/cidade e marca como vendido |

## 8. Tarefas
- [x] BE adicionar `HasValidCpfAsync` em `Identity.Contracts`/`Identity` e árvore inicial `ClassifiedsTree` em `Taxonomy`
- [x] BE criar novo módulo `Listings` (`Domain`, `Contracts`, `Application`, `Infrastructure`, `ListingsDbContext`, migração `InitialListings`, `ListingExpirationJob`, `ICategoryUsage`), registrar no `ModuleCatalog` / `Mawi.Market.sln` e seed de anúncios demo em `DemoData`
- [x] BE `Listings.UnitTests` (6/6), `ListingsTests` (`CA_CLS_01..07`, 7/7) e `ArchitectureTests` (52/52)
- [x] FE regenerar `@mawi-market/api-client`, adicionar chaves `pt-BR` em `@mawi-market/i18n`, criar `/desapega`, `/desapega/novo`, `/desapega/[slug]` e `/meus-anuncios` em `apps/web`
- [x] QA E2E `e2e/tests/desapega-anuncio.spec.ts` (1/1), `dotnet test` (174/174 integração) e `turbo run lint typecheck test` (39/39)
- [x] DOCS fechar `SPEC-CLS-001`, `docs/specs/README.md` e `docs/90-roadmap-checklists.md` (`F4-BE-01`)

## 9. Decisões aprovadas (2026-12-16)
1. **Critério transitório de nível V1 (até haver KYC com selfie via `ADR-005`)**: **aprovado** — `V1 = conta com CPF válido cadastrado` (`IAccountDirectory.HasValidCpfAsync`), mantendo pagamento protegido travado até o `ADR-005`.
2. **Limites padrão V0 / V1 (`RN-CLS-03`)**: **aprovado** — V0 = 3 ativos por categoria raiz (10 total); V1 = 10 por categoria raiz (30 total), parametrizáveis em `ListingsOptions`.
3. **Escopo de telas nesta etapa**: **aprovado** — backend completo + telas iniciais do Desapega em `apps/web` (`/desapega`, `/desapega/novo`, `/desapega/[slug]`, `/meus-anuncios`) e E2E web; telas mobile completas (câmera/chat) e SEO avançado entram na Etapa 23.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-16 | 0.1 | Proposta inicial do módulo `listings` (`F4-BE-01`, Etapa 18) | Antigravity |
| 2026-12-16 | 1.0 | Implementação concluída: módulo `Listings`, remoção de EXIF no `SkiaImageProcessor`, árvore `ClassifiedsTree`, telas web do Desapega, 6/6 unit, 7/7 integração, 52/52 arquitetura, 39/39 turbo e E2E `desapega-anuncio.spec.ts` | Antigravity |
