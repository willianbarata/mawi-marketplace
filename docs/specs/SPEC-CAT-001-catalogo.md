# SPEC-CAT-001 — Catálogo da loja: cardápio, complementos e disponibilidade

Status: Aprovada (dono do produto, 2026-12-14)
Módulo: `catalog` · Fase: F1 (F1-BE-05, F1-WEB-01, F1-APP-02) · Autor: Claude · Data: 2026-12-14
Specs relacionadas: [docs/32](../32-delivery.md), [docs/31 §2](../31-marketplace-lojas.md), [SPEC-TAX-001](SPEC-TAX-001-categorias.md), [SPEC-SEL-001](SPEC-SEL-001-cadastro-de-loja.md)

## 1. Contexto e problema
Para a Entrega, a loja precisa montar o cardápio: seções, itens com foto e preço, **complementos** (ex.: "Escolha a borda", mín. 0, máx. 1), tamanhos e horários. Na hora do rush, esgotar um item tem de levar um toque. O módulo `_Template` da F0 é a base técnica e será substituído por este.

## 2. Histórias de usuário
- Como **dono de restaurante**, quero montar meu cardápio com seções, itens, fotos e complementos, para vender pelo MAWI.
- Como **atendente**, quero esgotar e reativar um item em um toque no MAWI Parceiro, para não receber pedido do que acabou.
- Como **revenda de água e gás**, quero cadastrar "Gás P13 (troca)" e "Água 20 L (com vasilhame)", com os atributos da categoria.
- Como **dono**, quero que o café da manhã só apareça até as 11 h, para não vender fora de hora.
- Como **consumidor**, quero ver o cardápio com preços certos e complementos claros.

## 3. Regras de negócio
- RN-CAT-01: Item = nome, descrição, foto(s), categoria da plataforma (SPEC-TAX-001), seção do cardápio, preço em centavos, atributos obrigatórios da categoria.
- RN-CAT-02: Grupos de complementos com mín./máx. e opções com preço adicional (pode ser 0); um grupo pode ser reaproveitado em vários itens.
- RN-CAT-03: Tamanhos (variações) com preço próprio; complemento pode ter preço por tamanho (pizza).
- RN-CAT-04: Disponibilidade = loja aberta **e** item ativo **e** não esgotado **e** dentro do horário do item (se houver).
- RN-CAT-05: Item de categoria com licença exigida só é publicado se a loja tiver a licença válida (CA-SEL-01/07); se a licença vencer, o item sai do ar automaticamente.
- RN-CAT-06: Preço exibido = preço cobrado. Alterar preço não afeta pedidos já feitos (o pedido guarda a cópia).
- RN-CAT-07: Item proibido pela categoria não é cadastrável.
- RN-CAT-08: Estoque numérico é opcional (Lojas, F3); na Entrega vale o "esgotado" manual.
- RN-CAT-09: Pizza meio a meio: até 2 sabores, preço = maior preço (padrão do mercado; configurável depois).

## 4. Critérios de aceite
- CA-CAT-01: **Dado** um grupo "Borda" com mín. 0 e máx. 1, **quando** o pedido traz 2 bordas, **então** o servidor recusa com `catalog.options_out_of_range`.
- CA-CAT-02: **Dado** um item esgotado, **quando** o consumidor abre o cardápio, **então** o item aparece como "esgotado" e não entra no carrinho.
- CA-CAT-03: **Dado** um item com horário até 11:00 na cidade da loja, **quando** são 11:01, **então** ele não está disponível.
- CA-CAT-04: **Dado** uma revenda sem licença ANP válida, **quando** tenta publicar "Gás P13", **então** recebe `sellers.license_required`.
- CA-CAT-05: **Dado** um atendente no MAWI Parceiro, **quando** esgota um item, **então** o cardápio público reflete em até 5 s.
- CA-CAT-06: **Dado** pizza grande meio calabresa (R$ 59,90) meio quatro queijos (R$ 62,90), **quando** o preço é calculado, **então** é R$ 62,90.

## 5. Fora do escopo
- Carrinho, checkout e pedido — F2.
- Importação do cardápio do MAWI Gestão ou de planilha — F3 (conector) / pós-piloto.
- Variações de produto de varejo (cor, tamanho de roupa) e estoque — F3.

## 6. Plano técnico
### 6.1 Domínio
`Menu` por loja com `MenuSection`s; `Item` (raiz, `IOwnedBySeller`): seções, preço, tamanhos, grupos de complementos, atributos, fotos, status (rascunho, ativo, esgotado, inativo, bloqueado por regra), horários. `OptionGroup` (raiz, `IOwnedBySeller`). Serviço de domínio `PriceCalculator` (usado também no checkout da F2). Eventos `ItemPublished`, `ItemSoldOut`, `ItemBlocked`.
### 6.2 Aplicação
`CreateItem`, `UpdateItem`, `SetItemStatus` (esgotar/reativar), `ReorderMenu`, `UpsertOptionGroup`, `UploadPhoto`; consultas `GetSellerMenu` (portal) e `GetPublicMenu(sellerSlug)`.
### 6.3 API
| Método | Rota | Permissão | Resposta |
|---|---|---|---|
| GET/POST/PATCH/DELETE | `/api/v1/seller/catalog/items` | dono/gerente (atendente: só status) | 200/201/204 |
| POST | `/api/v1/seller/catalog/items/{id}/publish` \| `deactivate` | dono/gerente | 204 |
| POST | `/api/v1/seller/catalog/items/{id}/sold-out` \| `available` | membro da loja | 204 |
| GET/PUT | `/api/v1/seller/catalog/menu` | dono/gerente | 200 |
| GET/POST/PATCH | `/api/v1/seller/catalog/option-groups` | dono/gerente | 200/201 |
| GET | `/api/v1/public/sellers/{slug}/menu` | anônimo (cache curto) | 200 |
### 6.4 Banco
Schema `catalog`: `items`, `item_sizes`, `option_groups`, `options`, `item_option_groups`, `menu_sections`, `item_photos` — todos com `seller_id` (filtro global). Fotos no S3 com miniaturas.
### 6.5 Integrações e eventos
Consome `CategoryRulesChanged`, `LicenseExpired`, `SellerSuspended`. Publica para o motor de busca (ADR-003) e, no futuro, para a API de Parceiros.
### 6.6 Frontend
Portal do Parceiro: editor de cardápio (seções arrastáveis, item com foto, complementos). MAWI Parceiro (app): lista com chave "esgotado" por item. App MAWI/web: página da loja com cardápio (visual na F1, compra na F2).
### 6.7 Segurança
Isolamento entre vendedores (suíte automática). Imagens: tamanho máximo, tipos permitidos, remoção de metadados (EXIF com localização).
### 6.8 Observabilidade
Itens por status por loja; tempo de propagação do "esgotado".

## 7. Plano de testes
| CA | Tipo | Nome do teste |
|---|---|---|
| CA-CAT-01, 06 | Unidade (`PriceCalculator`) | `CA_CAT_0x_...` |
| CA-CAT-02..05 | Integração | `CA_CAT_0x_...` |
| Todos os `/seller/catalog/*` | Suíte de isolamento | automática |
| Montar cardápio | E2E (Playwright) | `menu-editor` |

## 8. Tarefas
- [x] BE módulo `catalog` (substitui o `_Template` no Portal e no MAWI Parceiro)
- [x] BE upload de fotos (S3) com miniaturas (v1.2)
- [x] FE editor de cardápio (portal) e "esgotar" (app parceiro)
- [x] FE cardápio público (app e web), sem compra
- [x] QA testes da seção 7 (`PriceCalculatorTests`, `CatalogTests`, isolamento automático, E2E `menu-editor` e `cardapio-publico`)

## 9. Pontos em aberto
1. Regra da pizza meio a meio: **maior preço** (proposto) ou média? Cada loja escolhe?

### 9.1 Notas da implementação (v1.1)
- **Banco**: `items` (tamanhos, grupos e atributos em jsonb), `option_groups` (opções em jsonb) e `menu_sections`, todos com `seller_id` e filtro global. As tabelas `item_sizes`, `options`, `item_option_groups` e `item_photos` do §6.4 não foram criadas: o item é lido e gravado inteiro, e as fotos esperam o S3.
- **Status**: rascunho → publicar (confere categoria visível e não proibida, atributos obrigatórios e licenças) → no ar ⇄ esgotado; tirar do ar; bloqueado por regra (`license_required`, `category_prohibited`). Item no ar que é editado continua tendo de cumprir as regras.
- **Bloqueio automático**: `LicenseExpiredIntegrationEvent` tira do ar os itens das categorias que exigem a licença (RN-CAT-05, CA-SEL-02); `CategoryRulesChangedIntegrationEvent` reavalia os itens das categorias afetadas em todas as lojas e devolve ao ar quando a regra volta a ser cumprida. A gravação é feita loja por loja, com o vendedor no contexto (proteção de dono do banco). Contagem de itens afetados no log (§6.8).
- **Loja aberta** (RN-CAT-04): até existir o horário da loja (SPEC-SEL-002, **proposta**), "aberta" = loja visível (aprovada e em cidade aberta).
- **Fuso**: horários de item na hora de Brasília (`America/Sao_Paulo`), igual em todas as cidades do piloto; vira dado da cidade quando houver outro fuso.
- **Cache**: cardápio público com 2 s de cache no servidor (OutputCache) + `max-age=3` no navegador/CDN; o "esgotado" chega em até 5 s (CA-CAT-05). App e site atualizam a cada 15 s. (v1.2: o cache no servidor entrou pelo teste de carga "sexta à noite".)
- **Fotos (v1.2)**: até 5 por item (a primeira é a capa), JPEG/PNG/WebP de até 5 MB **conferidos decodificando a imagem** (SkiaSharp, MIT); miniatura JPEG de 400 px. Guardadas no S3 (SeaweedFS em dev) em `public/catalog/{loja}/{item}/` e servidas por `GET /api/v1/files/public/...` com cache longo; o item guarda a lista em jsonb (`items.photos`) em vez da tabela `item_photos`. Rotas `POST /seller/catalog/items/{id}/photos` (multipart) e `DELETE .../photos/{photoId}`; excluir o item apaga as fotos. Portal: fotos no editor do item; App e site mostram a capa no cardápio.
- **Preço**: `PriceCalculator` no domínio recusa grupo fora do mínimo/máximo, opção de fora do item, tamanho inválido e item indisponível; meio a meio cobra o maior preço (§9, ponto 1, segue aberto para o dono) e exige os dois sabores na mesma seção e com o mesmo tamanho. Será usado pelo checkout da F2.
- **Eventos** `ItemPublished`, `ItemSoldOut` e `ItemBlocked` ainda não são publicados: não há consumidor (busca é F3, ADR-003; API de Parceiros é F3).
- **Telas**: Portal do Parceiro (aba Cardápio: seções, itens, tamanhos, complementos, atributos da categoria, horário; ordem por botões ↑/↓); MAWI Parceiro (login por telefone, escolha da loja, chave "esgotado"); App MAWI `/store/{slug}` e site `/lojas/{slug}` (só visual). A loja ainda não é encontrável pela busca: o link direto é o caminho na F1.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-14 | 0.1 | Rascunho inicial | Claude |
| 2026-12-14 | 1.0 | Aprovada pelo dono do produto; pontos em aberto seguem pendentes sem bloquear o início | Dono do produto |
| 2026-12-15 | 1.1 | Implementada sem fotos (S3 pendente): tabelas com jsonb, rotas de publicar/tirar do ar, bloqueio automático, "loja aberta" provisória (§9.1) | Claude |
| 2026-12-15 | 1.2 | Fotos do item no S3 com miniatura (RN-CAT-01); cache de 2 s no servidor para o cardápio público (§9.1) | Claude |
