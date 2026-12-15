# SPEC-CAT-002 — Catálogo de varejo: produto com variações, estoque e importação por planilha

Status: **Aprovada · implementada (v1.0)** (dono do produto, 2026-12-15)
Módulo: `catalog` (com reserva integrada ao `ordering` e árvore inicial em `taxonomy`) · Fase: F3 (Bloco B — Etapa 11) · Autor: Antigravity · Data: 2026-12-15
Specs relacionadas: [SPEC-CAT-001](SPEC-CAT-001-catalogo.md), [SPEC-ORD-001](SPEC-ORD-001-pedido-delivery.md), [SPEC-TAX-001](SPEC-TAX-001-categorias.md), [SPEC-SEL-001](SPEC-SEL-001-cadastro-de-loja.md), [docs/31 §2](../31-marketplace-lojas.md)

## 1. Contexto e problema
A `SPEC-CAT-001` atende o cardápio da vertical **Entrega** (seções, complementos, tamanhos de pizza, disponibilidade por horário e "esgotado" manual — `RN-CAT-08`). Para iniciar a **F3 — Lojas (marketplace de varejo)**, as lojas da cidade precisam cadastrar **produtos físicos** com:
- **Variações** (ex.: tamanho, cor, voltagem) com **SKU** único na loja e código de barras (**EAN/GTIN**) opcional;
- **Peso e dimensões** (gramas e cm) para cálculo futuro de entrega;
- **Estoque numérico por variação**, com **reserva atômica no checkout** para jamais vender acima do disponível mesmo sob pedidos simultâneos;
- **Preço promocional com vigência** validado contra o histórico de 30 dias (`RN-MKT-02`);
- **Importação em lote via CSV ou XLSX** no Portal do Parceiro com relatório detalhado de erros por linha, evitando que lojas com centenas de produtos precisem cadastrar um a um.

Atores envolvidos (`docs/01`):
- **A03/A04 (Dono e gerente da loja)**: cadastram produtos, variações, preços, estoque e importam planilhas CSV/XLSX no Portal do Parceiro.
- **A05 (Atendente / estoque)**: ajusta estoque disponível rapidamente.
- **A01 (Consumidor)**: visualiza produtos e variações (incluindo "esgotado" com opção "avise-me") e compra com garantia de reserva no checkout.

Regulatório (`docs/03`):
- **CDC / promoção verdadeira (`RN-MKT-02`)**: impede "maquiagem de preço" (subir o preço "de" para fingir desconto).
- **Categorias proibidas e reguladas (`RN-MKT-03`, `docs/03 §5`)**: mesmas regras do `taxonomy` (bloqueia proibidos; exige licença válida aprovada para categorias reguladas).

## 2. Histórias de usuário
- Como **lojista de varejo**, quero cadastrar produtos com variações (ex.: cor e tamanho), SKU, código de barras, peso/dimensões, fotos e estoque por variação, para vender minha loja no MAWI.
- Como **lojista**, quero aplicar um preço promocional com data de início e fim, sabendo que o sistema valida o preço "de" conforme o histórico dos últimos 30 dias.
- Como **lojista com muitos itens**, quero baixar um modelo de planilha e importar meus produtos em **CSV ou XLSX**, recebendo um relatório claro com o que foi importado e os erros por linha.
- Como **consumidor**, quero ver claramente quando uma variação está esgotada e poder pedir "avise-me" quando voltar ao estoque, sem nunca conseguir finalizar compra de algo sem estoque.
- Como **plataforma**, preciso garantir que dois consumidores comprando a última unidade ao mesmo tempo nunca deixem o estoque negativo.

## 3. Regras de negócio
- **RN-CAT2-01 (Produto e variações)**: um `Product` (vertical `stores`) pertence a uma loja (`IOwnedBySeller`) e tem nome (2–120 caracteres), descrição (até 2.000 caracteres), categoria da vertical `stores` (`taxonomy`), marca (opcional), peso em gramas (`> 0`), dimensões em cm (`largura`, `altura`, `comprimento`, todos `> 0`), atributos obrigatórios da categoria, até **8 fotos** (reaproveitando `IFileStorage` + miniatura 400 px), status (`draft`, `active`, `inactive`, `blocked`) e de **1 a 50 variações** (`ProductVariant`).
- **RN-CAT2-02 (SKU, atributos da variação e EAN)**: cada variação possui **SKU** obrigatório (2–60 caracteres, único dentro da mesma loja — case-insensitive), nome/opções de variação (ex.: `{"cor":"Preto","tamanho":"M"}`, vazio permitido quando produto tem variação única "Padrão"), código de barras EAN/GTIN opcional (8, 12, 13 ou 14 dígitos numéricos), preço regular (`PriceCents > 0`), estoque físico (`StockOnHand >= 0`) e estoque reservado (`StockReserved >= 0`, sempre `<= StockOnHand`). Estoque disponível = `StockOnHand - StockReserved`.
- **RN-CAT2-03 (`RN-MKT-01` — Esgotado e "avise-me")**: variação com estoque disponível `== 0` (ou produto cujas todas as variações têm disponível `== 0`) permanece **visível** na vitrine pública marcada como `"esgotado"` (`available = false`, `soldOut = true`), **nunca vendável** (recusada no carrinho e no checkout com `catalog.out_of_stock`). Consumidor autenticado pode registrar alerta "avise-me" na variação esgotada (`stock_alerts`); quando o estoque disponível volta de `0` para `> 0`, os alertas pendentes são marcados e geram evento `ProductBackInStockIntegrationEvent` (para notificação).
- **RN-CAT2-04 (`RN-MKT-02` — Preço promocional e histórico de 30 dias)**: uma variação pode ter `PromoPriceCents` (`> 0` e `< PriceCents`), `PromoStartsAt` e `PromoEndsAt` (`PromoEndsAt > PromoStartsAt`). Toda criação e alteração de `PriceCents` grava uma entrada append-only em `catalog.variant_price_history`. Para configurar promoção, o preço "de" (`PriceCents`) **não pode ser maior que o menor preço regular praticado nos últimos 30 dias** (evitando elevar o preço antes da promoção); se violar, a API recusa com `catalog.promo_price_invalid`. Durante a vigência, o preço efetivo cobrado e exibido é `PromoPriceCents`, acompanhado de `CompareAtPriceCents = PriceCents`.
- **RN-CAT2-05 (`RN-MKT-03` — Regras de categoria e licenças)**: publicar ou manter ativo um produto exige categoria visível da vertical `stores`, não proibida, com atributos obrigatórios preenchidos e todas as licenças exigidas válidas na loja. Reage aos mesmos eventos `CategoryRulesChangedIntegrationEvent` e `LicenseExpiredIntegrationEvent` que os itens de cardápio.
- **RN-CAT2-06 (Reserva atômica de estoque no checkout)**:
  - Ao fechar o pedido (`PlaceOrder`), todas as linhas de produto com controle de estoque são reservadas **atomicamente em uma única transação** no banco, ordenadas por `VariantId` crescente (evitando deadlocks), via `UPDATE catalog.product_variants SET stock_reserved = stock_reserved + @qty WHERE id = @id AND (stock_on_hand - stock_reserved) >= @qty` + registro em `catalog.stock_reservations (order_id, variant_id, quantity, status = 'reserved', expires_at)`.
  - Se qualquer variação não tiver saldo suficiente, toda a transação sofre rollback e o checkout falha com `409 Conflict` (`catalog.out_of_stock`). A constraint `CHECK (stock_on_hand >= 0 AND stock_reserved >= 0 AND stock_reserved <= stock_on_hand)` no PostgreSQL garante invariante física no banco.
  - **Confirmação (baixa definitiva)**: quando o pagamento é confirmado (ou pedido na entrega é criado já em `awaiting_acceptance`), a reserva passa para `committed` (`stock_on_hand -= qty`, `stock_reserved -= qty`), de forma idempotente por `order_id`.
  - **Liberação**: quando o pedido é cancelado, recusado pela loja ou expira (ex.: Pix vencido em 15 min), a reserva volta ao estoque (`released` se ainda reservada → `stock_reserved -= qty`; ou `restocked` se já estava `committed` → `stock_on_hand += qty`), de forma idempotente.
  - **Expiração de segurança**: job periódico no `catalog` libera reservas `reserved` cujo `expires_at` já passou (fallback caso o evento de cancelamento atrase).
- **RN-CAT2-07 (Ajuste manual de estoque)**: dono, gerente ou atendente pode ajustar o estoque de uma variação (`PATCH .../variants/{variantId}/stock`), definindo o novo `stockOnHand` (ou delta); não é permitido reduzir `stockOnHand` abaixo de `stockReserved` (`catalog.stock_below_reserved`, 409).
- **RN-CAT2-08 (Importação CSV/XLSX por linha)**: somente dono ou gerente pode importar planilhas `.csv` (UTF-8 com ou sem BOM, delimitador `,` ou `;`) ou `.xlsx` (até **5 MB** e até **1.000 linhas** por arquivo). A importação é **parcial por produto/linha com relatório completo**: linhas válidas criam ou atualizam por **SKU** (upsert por `(seller_id, sku)`), enquanto linhas inválidas são rejeitadas individualmente sem derrubar as demais, retornando lista estruturada `{ lineNumber, sku, field, code, message }` + contadores (`created`, `updated`, `failed`).
- **RN-CAT2-09 (Permissões e isolamento)**: CRUD de produtos, variações, fotos e importação exige `owner` ou `manager` (`catalog.role_forbidden`, 403); ajuste de estoque aceita `owner`, `manager` ou `attendant`. Todas as tabelas novas possuem `seller_id` e filtro global `IOwnedBySeller`; todas as rotas `/api/v1/seller/catalog/*` entram automaticamente em `SellerIsolationTests`.

## 4. Critérios de aceite (viram testes)
- **CA-CAT2-01 (CRUD + variações + SKU único)**: **Dado** uma loja aprovada, **quando** o dono cria um produto com 2 variações (ex.: `CAM-P-PRT` e `CAM-M-PRT`), envia foto e publica, **então** o produto e suas variações aparecem na consulta pública com estoque disponível, e tentar reutilizar o mesmo SKU em outro produto da mesma loja falha com `409 Conflict` (`catalog.sku_duplicate`).
- **CA-CAT2-02 (`RN-MKT-01` — Esgotado + "avise-me")**: **Dado** um produto publicado cuja variação tem estoque `0`, **quando** consultado na vitrine pública, **então** aparece visível com `soldOut = true` e `available = false`; tentar adicioná-lo ao carrinho/checkout falha com `catalog.out_of_stock`; consumidor autenticado consegue registrar "avise-me" e, ao o lojista repor o estoque para `5`, o alerta é marcado como notificado e o evento `ProductBackInStockIntegrationEvent` é enfileirado no Outbox.
- **CA-CAT2-03 (`RN-MKT-02` — Promoção falsa bloqueada)**: **Dado** uma variação criada a R$ 100,00 cujo preço regular é aumentado para R$ 150,00 dentro dos últimos 30 dias, **quando** o lojista tenta ativar promoção "de R$ 150,00 por R$ 110,00", **então** a API recusa com `400` (`catalog.promo_price_invalid`); já uma promoção "de R$ 100,00 por R$ 85,00" com vigência válida é aceita e cobrada a R$ 85,00 no checkout.
- **CA-CAT2-04 (`RN-MKT-03` — Categoria proibida / licença)**: **Dado** um produto em categoria regulada (ou proibida), **quando** a loja não tem licença válida (ou a categoria é proibida), **então** a publicação falha com `sellers.license_required` (ou `catalog.category_prohibited`).
- **CA-CAT2-05 (Concorrência — estoque nunca negativo)**: **Dado** uma variação publicada com **estoque = 3**, **quando** **10 checkouts simultâneos** tentam comprar 1 unidade cada em paralelo, **então** exatamente **3 pedidos** são criados com sucesso, **7 falham** com `409 Conflict` (`catalog.out_of_stock`) e o saldo final no banco é `available == 0` (nunca negativo).
- **CA-CAT2-06 (Liberação de estoque em cancelamento/recusa/expiração)**: **Dado** um pedido com reserva de 2 unidades de uma variação (estoque inicial 5 → disponível 3), **quando** o pedido é cancelado ou o pagamento Pix expira, **então** a reserva é liberada e o estoque disponível volta exatamente para **5** (e repetir a liberação é idempotente).
- **CA-CAT2-07 (Importação CSV e XLSX com relatório por linha)**: **Dado** uma planilha CSV e uma planilha XLSX contendo linhas válidas (novo SKU + atualização de SKU existente) e linhas inválidas (preço negativo, categoria inexistente, SKU repetido na mesma planilha, EAN inválido), **quando** importadas no endpoint `/api/v1/seller/catalog/products/import`, **então** as linhas válidas são criadas/atualizadas, as inválidas retornam com `lineNumber` e motivo claro, e um arquivo inválido/grande demais é recusado.
- **CA-CAT2-08 (Isolamento e papéis)**: **Dado** um atendente tentando criar/importar produto ou uma loja B tentando editar/ajustar estoque de produto da loja A, **então** recebe `403` / `404` conforme regra; todas as novas rotas `/seller/catalog/*` passam na suíte automática `SellerIsolationTests`.

## 5. Fora do escopo
- Carrinho com várias lojas simultâneas e subpedidos (Etapa 12 — `SPEC-MKT-001`).
- Prazo de aceite de varejo, devoluções e arrependimento em 7 dias (Etapa 13 — `SPEC-MKT-002`).
- Motor de busca com facetas (Etapa 14 — `SPEC-SRC-001`).
- Aba Lojas no app MAWI e página pública `/produtos/[slug]` com SEO `Product` no site (Etapa 17 — Telas de Lojas).
- Sincronização de estoque via API de Parceiros / conector MAWI Gestão (Etapas 15–16).

## 6. Plano técnico
### 6.1 Domínio
No módulo `Catalog.Domain`:
- `Product` (`AggregateRoot<Guid>`, `IOwnedBySeller`): `SellerId`, `CategoryId`, `Name`, `Slug`, `Description`, `Brand`, `WeightGrams`, `WidthCm`, `HeightCm`, `LengthCm`, `Attributes` (`Dictionary<string,string>`), `Photos` (`List<ItemPhoto>`, até 8), `Status` (`ItemStatus`: `Draft`, `Active`, `Inactive`, `Blocked`), `BlockReason`, `Variants` (`List<ProductVariant>`), `CreatedAt`, `UpdatedAt`.
- `ProductVariant` (`Entity<Guid>`, `IOwnedBySeller`): `ProductId`, `SellerId`, `Sku`, `NormalizedSku`, `Name`, `Options` (`Dictionary<string,string>`), `Barcode` (EAN/GTIN opcional), `PriceCents`, `PromoPriceCents`, `PromoStartsAt`, `PromoEndsAt`, `StockOnHand`, `StockReserved`, `Active`.
  - Propriedade calculada `AvailableStock => StockOnHand - StockReserved`.
  - Método `EffectivePriceAt(DateTimeOffset utcNow)` → `(long PriceCents, long? CompareAtPriceCents)`.
  - Validação `ValidatePromo(long minRegularPriceLast30Days, DateTimeOffset now)` (`RN-MKT-02`).
- `VariantPriceHistory` (`Entity<Guid>`, `IOwnedBySeller`): `VariantId`, `SellerId`, `PriceCents`, `RecordedAt`.
- `StockReservation` (`Entity<Guid>`, `IOwnedBySeller`): `OrderId`, `VariantId`, `SellerId`, `Quantity`, `Status` (`Reserved`, `Committed`, `Released`, `Restocked`), `ExpiresAt`, `CreatedAt`, `UpdatedAt`.
- `StockAlert` (`Entity<Guid>`, `IOwnedBySeller`): `ProductId`, `VariantId`, `SellerId`, `AccountId`, `CreatedAt`, `NotifiedAt`.
- Novos erros em `CatalogErrors`: `ProductNotFound`, `VariantNotFound`, `InvalidProduct`, `InvalidVariant`, `SkuDuplicate`, `OutOfStock`, `StockBelowReserved`, `PromoPriceInvalid`, `ImportFileInvalid`, `ImportTooManyRows`.

### 6.2 Aplicação
Em `Catalog.Application`:
- **Portal (vendedor)**:
  - `ListSellerProductsQuery`, `GetSellerProductQuery(Guid Id)`
  - `CreateProductCommand(ProductRequest Body) : ICommand<ProductDto>`
  - `UpdateProductCommand(Guid Id, ProductRequest Body) : ICommand<ProductDto>`
  - `DeleteProductCommand(Guid Id) : ICommand` (bloqueia se houver reserva ativa; apaga fotos no storage)
  - `PublishProductCommand(Guid Id)` / `DeactivateProductCommand(Guid Id)`
  - `UploadProductPhotoCommand(Guid ProductId, byte[] Bytes)` / `DeleteProductPhotoCommand(Guid ProductId, Guid PhotoId)`
  - `AdjustVariantStockCommand(Guid ProductId, Guid VariantId, int StockOnHand) : ICommand<ProductVariantDto>` (aceita `owner`, `manager`, `attendant`; dispara `ProductBackInStockIntegrationEvent` quando disponível passa de `0` → `> 0`)
  - `ImportProductsCommand(string FileName, byte[] Bytes) : ICommand<ImportProductsResultDto>` (parser CSV built-in + `MiniExcel` Apache-2.0 para `.xlsx`)
  - `GetImportTemplateQuery(string Format)` (`csv` ou `xlsx` com cabeçalhos e linha de exemplo)
- **Público / Consumidor**:
  - `ListPublicProductsQuery(string Slug)` — produtos ativos de loja visível (aprovada em cidade aberta), trazendo variações com `available`, `soldOut`, `priceCents`, `compareAtPriceCents`, `availableStock`
  - `GetPublicProductQuery(string Slug, Guid ProductId)`
  - `SubscribeStockAlertCommand(Guid ProductId, Guid VariantId) : ICommand` (consumidor autenticado — idempotente)
- **Contratos inter-módulos (`Catalog.Contracts`)**:
  - `IInventoryService`:
    - `ReserveAsync(Guid orderId, Guid sellerId, IReadOnlyList<StockReservationLine> lines, DateTimeOffset expiresAt, CancellationToken ct)`
    - `CommitAsync(Guid orderId, CancellationToken ct)`
    - `ReleaseAsync(Guid orderId, CancellationToken ct)`
  - `IMenuPricing` (estendido com `VariantId` opcional em `PriceLineRequest`, ou `PriceAsync` resolve `Item` de cardápio OU `Product`+`ProductVariant` de varejo, retornando `HasStockControl = true` e `VariantId` em `PricedLine` para o `Ordering` reservar/liberar estoque sem acoplar módulos!).
  - Novo evento de integração: `ProductBackInStockIntegrationEvent(Guid StoreId, Guid ProductId, Guid VariantId, string ProductName, string VariantName, IReadOnlyList<Guid> AccountIds)`.
- **Integração no `Ordering`**:
  - `CartLine` e `OrderLine` carregam `Guid? VariantId` (opcional, nulo para Delivery).
  - `PlaceOrderHandler` chama `IInventoryService.ReserveAsync(...)` quando houver linhas com `VariantId` (antes de concluir a gravação; se `SaveChangesAsync` falhar, libera a reserva no catch; se pagamento na entrega, já comita a reserva; se online, reserva com `expiresAt = now + 20 min` e `MarkPaidAsync` chama `CommitAsync`).
  - `CancelOrder`, `RejectOrder`, `CancelUnpaidAsync`, `ExpireOrdersJob` chamam `IInventoryService.ReleaseAsync(orderId)` (e `Catalog` também escuta `OrderStatusChangedIntegrationEvent` para estados terminais `cancelled`/`rejected`/`expired` como redundância idempotente).
- **Seed em `Taxonomy` e `DemoData`**:
  - `StoresTree.EnsureAsync` em `TaxonomyModule.cs` cria árvore inicial da vertical `stores` (se vazia): Moda e Acessórios (Roupas, Calçados), Casa e Construção (Utilidades domésticas, Ferramentas), Eletrônicos e Informática, Beleza e Perfumaria, Pet Shop, Papelaria e Brinquedos, Esportes e Lazer.
  - `DemoData.cs` cadastra os 3 produtos de varejo com variações e estoque do `Bazar Central` (`Sellers[3]`).

### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| `GET` | `/api/v1/seller/catalog/products` | membro (`RequireSeller`) | `catalog` | sim | `200 IReadOnlyList<ProductDto>` |
| `POST` | `/api/v1/seller/catalog/products` | dono/gerente | `catalog` | não | `201 ProductDto` / `400` / `409` |
| `GET` | `/api/v1/seller/catalog/products/{id}` | membro | `catalog` | sim | `200 ProductDto` / `404` |
| `PATCH` | `/api/v1/seller/catalog/products/{id}` | dono/gerente | `catalog` | sim | `200 ProductDto` / `400` / `409` |
| `DELETE` | `/api/v1/seller/catalog/products/{id}` | dono/gerente | `catalog` | sim | `204` / `409` |
| `POST` | `/api/v1/seller/catalog/products/{id}/publish` \| `/deactivate` | dono/gerente | `catalog` | sim | `204` / `400` / `409` |
| `POST` | `/api/v1/seller/catalog/products/{id}/photos` (`multipart`) | dono/gerente | `catalog` | não | `200 ProductDto` |
| `DELETE` | `/api/v1/seller/catalog/products/{id}/photos/{photoId}` | dono/gerente | `catalog` | sim | `204` |
| `PATCH` | `/api/v1/seller/catalog/products/{id}/variants/{variantId}/stock` | dono/gerente/atendente | `catalog` | sim | `200 ProductVariantDto` / `409` |
| `GET` | `/api/v1/seller/catalog/products/import/template?format=csv\|xlsx` | dono/gerente | `catalog` | sim | `200` (download arquivo) |
| `POST` | `/api/v1/seller/catalog/products/import` (`multipart`, `.csv`/`.xlsx`) | dono/gerente | `catalog` | sim (upsert por SKU) | `200 ImportProductsResultDto` / `400` |
| `GET` | `/api/v1/public/sellers/{slug}/products` | anônimo (`PublicCache.Short`) | `catalog` | sim | `200 PublicProductsDto` / `404` |
| `POST` | `/api/v1/me/stock-alerts` (`{ productId, variantId }`) | consumidor autenticado | `catalog` | sim | `204` / `400` / `404` |

### 6.4 Banco
Migração aditiva no schema `catalog` (`AddRetailCatalog`):
- `catalog.products`: `id`, `seller_id`, `category_id`, `name` (120), `slug` (140), `description` (2000), `brand` (80), `weight_grams`, `width_cm`, `height_cm`, `length_cm`, `attributes` (jsonb), `photos` (jsonb), `status` (20), `block_reason` (40), `created_at`, `updated_at`. Índices: `(seller_id, status)`, `(seller_id, slug)` único, `category_id`.
- `catalog.product_variants`: `id`, `product_id` (FK cascade), `seller_id`, `sku` (60), `normalized_sku` (60), `name` (80), `options` (jsonb), `barcode` (14), `price_cents`, `promo_price_cents`, `promo_starts_at`, `promo_ends_at`, `stock_on_hand`, `stock_reserved`, `active`.
  - Índice único: `(seller_id, normalized_sku)`.
  - Constraints SQL: `CHECK (stock_on_hand >= 0)`, `CHECK (stock_reserved >= 0)`, `CHECK (stock_reserved <= stock_on_hand)`, `CHECK (price_cents > 0)`.
- `catalog.variant_price_history`: `id`, `variant_id` (FK cascade), `seller_id`, `price_cents`, `recorded_at`. Índice: `(variant_id, recorded_at)`.
- `catalog.stock_reservations`: `id`, `order_id`, `variant_id` (FK restrict), `seller_id`, `quantity`, `status` (20), `expires_at`, `created_at`, `updated_at`. Índice único: `(order_id, variant_id)`; índice `(status, expires_at)`.
- `catalog.stock_alerts`: `id`, `seller_id`, `product_id`, `variant_id` (FK cascade), `account_id`, `created_at`, `notified_at`. Índice único parcial `(variant_id, account_id) WHERE notified_at IS NULL`.

Migração aditiva no schema `ordering` (`AddVariantIdToLines`): `cart.lines` e `order.lines` já são `jsonb`, portanto adicionar `Guid? VariantId = null` em `CartLine` e `OrderLine` é **retrocompatível sem quebra** (zero migração destrutiva).

### 6.5 Integrações e eventos
- `Catalog` consome `CategoryRulesChangedIntegrationEvent`, `LicenseExpiredIntegrationEvent` (aplicando também a `Product`) e `OrderStatusChangedIntegrationEvent` (garantia extra de liberação de reserva em cancelamento/recusa/expiração).
- `Catalog` publica `ProductBackInStockIntegrationEvent` via Outbox.
- Dependência nova no backend: **`MiniExcel`** (licença **Apache-2.0**, verificada — sem dependência comercial).

### 6.6 Frontend
Todas as strings em `packages/i18n/src/pt-BR.ts` e cores apenas por `@mawi-market/tokens`.
- **Portal do Parceiro (`apps/partner-web`)**:
  - Nova aba **"Produtos"** (`ProductsTab.tsx`, visível junto às demais abas da loja; permite que qualquer loja com produtos de varejo — ex.: `Bazar Central` — gerencie seu catálogo):
    - Listagem de produtos com status, capa, quantidade de variações, preço efetivo (e preço "de" riscado quando em promoção) e resumo de estoque (`disponível / reservado`).
    - Formulário de criar/editar produto com categoria da vertical `stores`, marca, peso/dimensões, atributos da categoria, fotos (`ProductPhotos`) e tabela dinâmica de **variações** (SKU, nome, atributos cor/tamanho, EAN, preço, promoção com vigência, estoque inicial).
    - Ajuste rápido de estoque inline por variação (também liberado para atendente).
    - Botões publicar/desativar.
    - Painel **"Importar planilha (CSV/XLSX)"**: botões "Baixar modelo CSV" e "Baixar modelo XLSX", upload do arquivo e exibição do **relatório detalhado** (criados, atualizados, falhas + tabela de erros por número da linha, SKU e mensagem).
- Telas de consumidor para a aba Lojas (`apps/mobile`, `apps/web`) ficam para a Etapa 17 (`Telas de Lojas`), conforme `docs/91`.

### 6.7 Segurança e LGPD
- Validação real do arquivo de importação (tamanho `<= 5 MB`, limite de `1.000` linhas, proteção contra CSV formula injection nos modelos exportados e rejeição de XML/ZIP corrompido no `.xlsx`).
- Fotos validadas via `IImageProcessor` (SkiaSharp), chaves sob `public/catalog/products/{sellerId:N}/{productId:N}/...`.
- Isolamento multi-vendedor garantido por `IOwnedBySeller` + filtro global + `SellerIsolationTests`.
- Sem dados pessoais novos além de `account_id` no alerta "avise-me" (que respeita a exclusão/anonimização de conta).

### 6.8 Observabilidade
- Logs estruturados na reserva/confirmação/liberação de estoque (`orderId`, `variantId`, `quantity`, `result`) e na importação em lote (`sellerId`, `fileName`, `created`, `updated`, `failed`, duração).
- Job de expiração de reservas loga quantidade de reservas expiradas liberadas.

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| RN-CAT2-01/02/04 | Unidade (`Catalog.UnitTests`) | `ProductModelTests` (SKU, EAN, dimensões, promoção vs histórico 30 dias, preço efetivo) |
| CA-CAT2-01 | Integração (`RetailCatalogTests`) | `CA_CAT2_01_Crud_de_produto_com_variacoes_foto_publicacao_e_sku_unico` |
| CA-CAT2-02 | Integração (`RetailCatalogTests`) | `CA_CAT2_02_Variacao_sem_estoque_fica_esgotada_com_avise_me` |
| CA-CAT2-03 | Integração (`RetailCatalogTests`) | `CA_CAT2_03_Promocao_valida_historico_de_30_dias_e_aplica_preco_no_checkout` |
| CA-CAT2-04 | Integração (`RetailCatalogTests`) | `CA_CAT2_04_Categoria_proibida_ou_sem_licenca_bloqueia_publicacao` |
| CA-CAT2-05 | Integração (`RetailCatalogTests`) | `CA_CAT2_05_Pedidos_simultaneos_nunca_deixam_estoque_negativo` |
| CA-CAT2-06 | Integração (`RetailCatalogTests`) | `CA_CAT2_06_Cancelamento_e_expiracao_liberam_estoque_de_forma_idempotente` |
| CA-CAT2-07 | Integração (`RetailCatalogTests`) | `CA_CAT2_07_Importacao_CSV_e_XLSX_gera_relatorio_de_erros_por_linha` |
| CA-CAT2-08 | Integração (`RetailCatalogTests` + `SellerIsolationTests`) | `CA_CAT2_08_Permissoes_e_isolamento_de_produtos_e_estoque` + suíte automática |
| Fluxo Portal | E2E Playwright | `e2e/tests/catalogo-varejo.spec.ts` (criar produto com variações, ajustar estoque, importar CSV com erro em 1 linha e conferir relatório no Portal) |

## 8. Tarefas
- [x] BE `Taxonomy`: árvore inicial da vertical `stores` (`StoresTree.EnsureAsync`)
- [x] BE `Catalog.Domain`: `Product`, `ProductVariant`, `VariantPriceHistory`, `StockReservation`, `StockAlert`, erros e testes unitários
- [x] BE `Catalog.Contracts` + `Catalog.Application`: CRUD produtos/variações/fotos/estoque, `IInventoryService`, `IMenuPricing` (suporte a produtos de varejo), alertas "avise-me", importação CSV/XLSX (`MiniExcel`, Apache-2.0) e templates
- [x] BE `Catalog.Infrastructure` + migração `AddRetailCatalog` + job de expiração de reservas + endpoints REST + `DemoData` (`Bazar Central`)
- [x] BE `Ordering`: suporte a `VariantId` no carrinho/pedido, reserva atômica no `PlaceOrder`, confirmação no pagamento e liberação no cancelamento/recusa/expiração
- [x] BE testes de integração `CA_CAT2_01..08` (incluindo teste de concorrência real com 10 pedidos simultâneos) + `SellerIsolationTests` + `ArchitectureTests`
- [x] FE regenerar `@mawi-market/api-client`, adicionar chaves `pt-BR` em `@mawi-market/i18n`, criar aba **Produtos** e importação CSV/XLSX no Portal (`apps/partner-web`)
- [x] QA Playwright E2E `catalogo-varejo.spec.ts` + `dotnet test` + `turbo run lint typecheck test`
- [x] DOCS fechar `SPEC-CAT-002`, `docs/specs/README.md` e `docs/90-roadmap-checklists.md`

## 9. Decisões aprovadas (2026-12-15)
1. **Promoção em produto novo (`RN-MKT-02`)**: bloqueia sempre que o preço "de" for maior que o menor preço regular registrado nos últimos 30 dias (impede maquiagem de preço sem travar ofertas de lançamento).
2. **Biblioteca XLSX**: `MiniExcel` 1.41.4 (Apache-2.0) para `.xlsx` + parser próprio RFC 4180 para `.csv` (`;` e `,`, UTF-8 com/sem BOM).
3. **Prazo da reserva de estoque para pagamento online**: 20 minutos (`OrderingOptions.UnpaidMinutes`), com confirmação na aprovação do pagamento e liberação imediata no cancelamento/recusa/expiração (+ job de segurança periódico).
4. **Aba "Produtos" no Portal**: exibida ao lado de "Cardápio", permitindo que qualquer loja cadastre itens de varejo sem flag rígido de tipo de loja.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial para aprovação do dono do produto | Antigravity |
| 2026-12-15 | 1.0 | Aprovada pelo dono do produto e implementada (`StoresTree`, `Product`/`ProductVariant`/reserva atômica no PostgreSQL, `MiniExcel` XLSX + CSV, `Ordering` integrado, `DemoData` Bazar Central, aba `Produtos` no Portal, `ProductModelTests`, `CA-CAT2-01..08` com concorrência 10× e E2E `catalogo-varejo.spec.ts`) | Antigravity |
