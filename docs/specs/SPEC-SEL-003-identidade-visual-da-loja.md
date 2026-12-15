# SPEC-SEL-003 — Identidade visual da loja (logo e capa)

Status: **Aprovada · implementada (v1.0)** (dono do produto, 2026-12-15)
Módulo: `sellers` (com exposição no `catalog`, Portal, Backoffice, App e Site) · Fase: F1/F2 (pendência de `F1-BE-02`) · Autor: Antigravity · Data: 2026-12-15
Specs relacionadas: [SPEC-SEL-001](SPEC-SEL-001-cadastro-de-loja.md), [SPEC-SEL-002](SPEC-SEL-002-horario-e-pausa-da-loja.md), [SPEC-CAT-001](SPEC-CAT-001-catalogo.md), [SPEC-WEB-001](SPEC-WEB-001-site-indexavel-e-pedido-web.md), [docs/31 §1](../31-marketplace-lojas.md), [docs/32 §2](../32-delivery.md)

## 1. Contexto e problema
Hoje as lojas aparecem no site, no app MAWI, no Portal do Parceiro e na fila de revisão do Backoffice apenas com texto (nome fantasia, bairro e status). A entrega de logo e capa ficou pendente no item `F1-BE-02` do roadmap e é o último item do Bloco A (F2) sem dependência externa.

Sem identidade visual, a vitrine perde reconhecimento de marca local, os cartões de lojas ficam homogêneos e o compartilhamento de links (Open Graph / WhatsApp) depende apenas de fotos de itens do cardápio.

Atores envolvidos (`docs/01`):
- **A03/A04 (Dono e gerente da loja)**: enviam, trocam ou removem a logo e a capa no Portal do Parceiro.
- **A01 (Consumidor)**: identifica a loja rapidamente na vitrine (site e app) e vê prévia rica ao compartilhar o link da loja.
- **A07 (Operador MAWI)**: visualiza logo e capa durante a revisão da loja no Backoffice para checar adequação básica antes de aprovar.

Regulatório (`docs/03`): sem dado pessoal ou documento sensível; imagens são estritamente públicas (`public/...`), sujeitas apenas às políticas gerais de conteúdo da plataforma.

## 2. Histórias de usuário
- Como **dono ou gerente de loja**, quero enviar e trocar a logo e a imagem de capa da minha loja no Portal do Parceiro, para que meus clientes reconheçam minha marca no app e no site.
- Como **dono ou gerente de loja**, quero remover a logo ou a capa quando precisar, sem deixar arquivos antigos órfãos no servidor.
- Como **consumidor**, quero ver a logo e a capa da loja nos cartões e no topo da página da loja no site e no app, para identificar rapidamente onde estou pedindo.
- Como **operador do Backoffice**, quero conferir a logo e a capa da loja na tela de revisão cadastral, para validar a apresentação da loja antes da aprovação.

## 3. Regras de negócio
- **RN-SEL3-01 (Permissão)**: somente **dono** (`owner`) ou **gerente** (`manager`) da loja (`actor.Role.CanEditStore()`) pode enviar ou remover logo e capa. Demais papéis (`attendant`, `kitchen`, `finance`, `courier`) recebem `sellers.role_forbidden` (403).
- **RN-SEL3-02 (Situação editável)**: logo e capa seguem a mesma regra de edição do perfil da loja (`UpdateProfile`): podem ser alterados em `draft`, `changes_requested`, `approved` e `suspended`, e são bloqueados em `in_review` e `rejected` (`sellers.not_editable`, 409).
- **RN-SEL3-03 (Validação real do arquivo)**: somente imagens **JPEG, PNG ou WebP** decodificadas de fato pelo servidor via `IImageProcessor` (SkiaSharp — nunca por extensão ou `Content-Type` informado pelo cliente) e com até **5 MB** (`FileKinds.MaxImageBytes`). Arquivo corrompido ou em formato não suportado retorna `sellers.image_invalid` (400); acima do limite retorna `files.too_big` (400).
- **RN-SEL3-04 (Armazenamento público, miniaturas e limpeza)**: cada imagem válida grava o original e a miniatura JPEG no `IFileStorage` sob prefixo público:
  - Logo: `public/sellers/{sellerId:N}/logo/{id:N}.{ext}` e `..._thumb.jpg` (miniatura cabendo em **256 px**).
  - Capa: `public/sellers/{sellerId:N}/cover/{id:N}.{ext}` e `..._thumb.jpg` (miniatura cabendo em **800 px**).
  - O novo `id` (UUIDv7) garante cache-busting automático nas URLs. Ao substituir ou remover, os arquivos anteriores (original e miniatura) são apagados do `IFileStorage` após persistir no banco.
- **RN-SEL3-05 (Opcionalidade e fallback)**: logo e capa são opcionais (não bloqueiam o envio da loja para análise). Quando ausentes, as interfaces exibem fallback limpo usando apenas tokens do design system (monograma com iniciais do nome fantasia para logo e faixa neutra para capa), sem ícone de imagem quebrada.
- **RN-SEL3-06 (SEO e compartilhamento)**: na página pública `/lojas/[slug]` (`apps/web`), o `og:image`, `twitter:image` e o JSON-LD `Restaurant.image` passam a priorizar `coverUrl ?? logoUrl ?? primeira foto do cardápio`, e o JSON-LD `Restaurant` inclui `logo: logoUrl` quando disponível.
- **RN-SEL3-07 (Auditoria e isolamento)**: todo upload ou remoção registra evento na trilha de auditoria da loja (`seller.logo_updated`, `seller.logo_removed`, `seller.cover_updated`, `seller.cover_removed`). Todas as rotas `/api/v1/seller/*` exigem `RequireSeller()` e entram automaticamente na suíte `SellerIsolationTests`.

## 4. Critérios de aceite (viram testes)
- **CA-SEL3-01**: **Dado** um dono ou gerente de uma loja editável, **quando** envia um PNG/JPEG/WebP válido para `PUT /api/v1/seller/logo` e `PUT /api/v1/seller/cover`, **então** a API retorna `200 OK` com `SellerProfileDto` preenchido (`logoUrl`, `logoThumbUrl`, `coverUrl`, `coverThumbUrl`), todas as URLs respondem `200 OK` sem login em `/api/v1/files/public/sellers/...` e a auditoria registra as ações.
- **CA-SEL3-02**: **Dado** um arquivo inválido (ex.: texto renomeado para `.png`, PDF ou bytes corrompidos) ou maior que 5 MB, **quando** enviado para `/api/v1/seller/logo` ou `/api/v1/seller/cover`, **então** a API recusa com `400` (`sellers.image_invalid` ou `files.too_big`) e não grava nada no banco nem no armazenamento.
- **CA-SEL3-03**: **Dado** uma loja que já possui logo e capa, **quando** o dono substitui a imagem por outra ou chama `DELETE /api/v1/seller/logo` (ou `/cover`), **então** o perfil passa a retornar as novas URLs (ou `null` na remoção) e os arquivos antigos (original e miniatura) são removidos do `IFileStorage`.
- **CA-SEL3-04**: **Dado** um atendente da loja ou uma conta de outra loja (`X-Seller-Id` alheio), **quando** tenta enviar ou remover logo ou capa, **então** recebe `403 Forbidden` (`sellers.role_forbidden` ou bloqueio de escopo de vendedor).
- **CA-SEL3-05**: **Dado** uma loja em análise (`in_review`), **quando** o dono tenta alterar logo ou capa, **então** recebe `409 Conflict` (`sellers.not_editable`).
- **CA-SEL3-06**: **Dado** uma loja aprovada em cidade aberta com logo e capa cadastrados, **quando** consultada pelas APIs públicas (`GET /api/v1/public/sellers`, `GET /api/v1/public/sellers/{slug}`, `GET /api/v1/public/stores/{slug}/menu`) e pelo Backoffice (`GET /api/v1/admin/sellers/{id}`), **então** as URLs de logo e capa são retornadas e exibidas na vitrine (site, app MAWI e Backoffice), incluindo `og:image` e JSON-LD `Restaurant.logo` no site.

## 5. Fora do escopo
- Recorte interativo (cropper) no frontend — a imagem é exibida com `object-fit: cover` e texto de orientação das proporções recomendadas.
- Moderação automática por IA / detecção de nudez ou marca registrada nas imagens (fica para `trust`, Etapa 19).
- Galeria de múltiplas capas ou banners promocionais sazonais.
- Envio de logo/capa pela API de Parceiros (Etapa 15).

## 6. Plano técnico
### 6.1 Domínio
No agregado `Seller` (`Mawi.Market.Modules.Sellers.Domain`):
- Novas propriedades: `LogoKey`, `LogoThumbKey`, `CoverKey`, `CoverThumbKey` (`string?`).
- Novo enum ou tipo auxiliar `StoreImageSlot { Logo, Cover }` e erro `SellerErrors.ImageInvalid` (`sellers.image_invalid`).
- Métodos de domínio:
  - `Result<(string? OldKey, string? OldThumbKey)> SetImage(Membership actor, StoreImageSlot slot, string key, string thumbKey)` — valida `actor.Role.CanEditStore()` (`RN-SEL3-01`) e status editável (`RN-SEL3-02`), atualiza as chaves e devolve as chaves anteriores para limpeza.
  - `Result<(string? OldKey, string? OldThumbKey)> RemoveImage(Membership actor, StoreImageSlot slot)` — mesmas validações; se já estiver vazio, é idempotente e retorna `(null, null)`.

### 6.2 Aplicação
Em `Mawi.Market.Modules.Sellers.Application`:
- `UploadSellerImageCommand(StoreImageSlot Slot, byte[] Bytes) : ICommand<SellerProfileDto>`
  - Carrega loja/membro via `Store.LoadAsync`; valida permissão e editabilidade antes de processar a imagem; valida tamanho `<= FileKinds.MaxImageBytes` e decodifica via `IImageProcessor.Process(bytes, thumbSize)` (`256` para logo, `800` para capa); grava no `IFileStorage`; chama `seller.SetImage(...)`; registra auditoria (`seller.logo_updated` / `seller.cover_updated`); salva unidade de trabalho; remove chaves antigas do `IFileStorage` (se existirem); devolve `SellerProfileDto`.
  - Em caso de falha ao salvar no banco, remove as chaves recém-gravadas para não deixar lixo.
- `RemoveSellerImageCommand(StoreImageSlot Slot) : ICommand<SellerProfileDto>`
  - Carrega loja/membro; chama `seller.RemoveImage(...)`; registra auditoria (`seller.logo_removed` / `seller.cover_removed`) se havia imagem; salva; remove chaves antigas do `IFileStorage`; devolve `SellerProfileDto`.
- DTOs enriquecidos com campos opcionais (compatíveis com clientes existentes):
  - `SellerProfileDto`: `LogoUrl`, `LogoThumbUrl`, `CoverUrl`, `CoverThumbUrl` (`string?`).
  - `SellerReviewDetailDto` (e `SellerReviewItemDto` opcionalmente com `LogoThumbUrl`): `LogoUrl`, `LogoThumbUrl`, `CoverUrl`, `CoverThumbUrl`.
  - `PublicSellerDto` e `PublicSellerCardDto`: `LogoUrl`, `LogoThumbUrl`, `CoverUrl`, `CoverThumbUrl`.
- Em `Sellers.Contracts`:
  - `VisibleSellerRef` recebe parâmetros opcionais no final (`string? LogoUrl = null, string? LogoThumbUrl = null, string? CoverUrl = null, string? CoverThumbUrl = null`), preenchidos por `SellerDirectory`.
- Em `Catalog.Application`:
  - `PublicMenuDto` recebe `string? LogoUrl = null, string? LogoThumbUrl = null, string? CoverUrl = null, string? CoverThumbUrl = null` a partir do `VisibleSellerRef`, permitindo que o app MAWI renderize logo e capa na tela da loja sem requisição extra.

### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| `PUT` | `/api/v1/seller/logo` (`multipart/form-data`, `file`) | dono/gerente (`RequireSeller`) | `sellers` | sim (substitui) | `200 SellerProfileDto` / `400` / `403` / `409` |
| `DELETE` | `/api/v1/seller/logo` | dono/gerente (`RequireSeller`) | `sellers` | sim | `200 SellerProfileDto` / `403` / `409` |
| `PUT` | `/api/v1/seller/cover` (`multipart/form-data`, `file`) | dono/gerente (`RequireSeller`) | `sellers` | sim (substitui) | `200 SellerProfileDto` / `400` / `403` / `409` |
| `DELETE` | `/api/v1/seller/cover` | dono/gerente (`RequireSeller`) | `sellers` | sim | `200 SellerProfileDto` / `403` / `409` |
| `GET` | `/api/v1/public/sellers` e `/api/v1/public/sellers/{slug}` | anônimo | `sellers` | sim | `200` (inclui URLs de logo e capa) |
| `GET` | `/api/v1/public/stores/{slug}/menu` | anônimo | `catalog` | sim | `200` (inclui URLs de logo e capa) |
| `GET` | `/api/v1/admin/sellers/{id}` | `sellers.review` | `sellers` | sim | `200` (inclui URLs de logo e capa) |

Servimento público das imagens já funciona via `/api/v1/files/{*key}` para qualquer chave com prefixo `public/` (com cache HTTP imutável / longo, pois cada upload gera novo UUID).

### 6.4 Banco
Migração aditiva (`AddSellerBranding`) na tabela `sellers.sellers`:
- `logo_key` (`varchar(200)`, nullable)
- `logo_thumb_key` (`varchar(200)`, nullable)
- `cover_key` (`varchar(200)`, nullable)
- `cover_thumb_key` (`varchar(200)`, nullable)

Sem nova tabela e sem quebra de dados existentes. Dono do registro: própria tabela `sellers.sellers` (`id`).

### 6.5 Integrações e eventos
- Nenhuma integração externa nova; reutiliza `IFileStorage` (SeaweedFS em dev, S3 em produção, `InMemoryFileStorage` nos testes) e `IImageProcessor` (SkiaSharp).
- `Catalog` lê as URLs via `ISellerDirectory.FindVisibleBySlugAsync` (`VisibleSellerRef`).
- O cache público `PublicCache.Short` (15 s) expira naturalmente após troca/remoção.

### 6.6 Frontend
Todas as novas strings em `packages/i18n/src/pt-BR.ts` e todas as cores via `@mawi-market/tokens` (zero hex).
- **Portal do Parceiro (`apps/partner-web`)**:
  - Novo componente `StoreBranding.tsx` exibido na aba **Dados da loja** de `StorePortal.tsx`.
  - Prévia da logo (avatar quadrado `80×80` com fallback de iniciais) e da capa (faixa `16:5` com fallback neutro), botões "Enviar logo" / "Trocar logo" / "Remover" e "Enviar capa" / "Trocar capa" / "Remover", orientações de formato/dimensão recomendada (`JPG, PNG ou WebP até 5 MB · recomendado 400×400 / 1200×400`), estado de carregamento e alerta de erro.
  - Desabilitado/somente leitura quando o usuário não for dono/gerente ou quando a loja estiver em análise/recusada.
- **Site (`apps/web`)**:
  - Home (`apps/web/src/app/page.tsx`): cartões de loja (`home-store-card`) passam a exibir a capa (miniatura) no topo e a logo (miniatura ou monograma) ao lado do nome da loja.
  - Página da loja (`apps/web/src/app/lojas/[slug]/page.tsx` e `StoreMenuClient.tsx`): banner de capa no cabeçalho + logo ao lado do nome/status; `seo.ts` prioriza `coverUrl ?? logoUrl ?? firstMenuPhotoUrl` para Open Graph e `Restaurant.image`, e adiciona `logo: logoUrl` no JSON-LD `Restaurant`.
- **App MAWI (`apps/mobile`)**:
  - Tela da loja (`apps/mobile/app/store/[slug].tsx`): exibe banner de capa (`coverThumbUrl`) e logo (`logoThumbUrl`) no cabeçalho com `accessibilityLabel` e fallback limpo quando ausentes.
- **Backoffice (`apps/backoffice`)**:
  - Detalhe de revisão da loja (`apps/backoffice/src/app/SellerReview.tsx`): bloco "Identidade visual" exibindo logo e capa (ou texto "Não enviada") para o operador validar antes de aprovar.
- **Dados demo (`DemoData.cs`)**:
  - Se a loja demo ainda não tiver logo/capa, grava uma logo e uma capa PNG simples geradas em memória (via SkiaSharp) para que a vitrine local já abra com identidade visual completa.

### 6.7 Segurança e LGPD
- Validação pelo conteúdo decodificado (`IImageProcessor`), evitando polyglots/SVG com script (SVG é explicitamente rejeitado pelo codec JPEG/PNG/WebP).
- Chaves geradas exclusivamente pelo servidor com `sellerId` + UUIDv7 (sem path traversal nem uso do nome original do arquivo).
- Sem dados pessoais; ações auditadas na trilha da loja (quem alterou/removeu e quando).
- Isolamento entre lojas garantido automaticamente por `SellerIsolationTests`.

### 6.8 Observabilidade
- Logs estruturados nos handlers de upload/remoção (`sellerId`, `slot`, tamanho em bytes, dimensões decodificadas).
- Erros de imagem inválida contabilizados nos códigos HTTP 400 (`sellers.image_invalid`).

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| CA-SEL3-01 | Integração (`SellersTests`) | `CA_SEL3_01_Upload_de_logo_e_capa_salva_miniaturas_publicas_e_audita` |
| CA-SEL3-02 | Integração (`SellersTests`) | `CA_SEL3_02_Imagem_invalida_ou_grande_demais_e_recusada` |
| CA-SEL3-03 | Integração (`SellersTests`) | `CA_SEL3_03_Substituir_e_remover_logo_e_capa_apaga_arquivos_antigos` |
| CA-SEL3-04 | Integração (`SellersTests` + `SellerIsolationTests`) | `CA_SEL3_04_Atendente_nao_pode_alterar_logo_nem_capa` + suíte automática `SellerIsolationTests` |
| CA-SEL3-05 | Integração (`SellersTests`) | `CA_SEL3_05_Loja_em_analise_nao_permite_alterar_logo_ou_capa` |
| CA-SEL3-06 | Integração (`SellersTests`) | `CA_SEL3_06_Vitrine_publica_cardapio_e_backoffice_expoem_logo_e_capa` |
| RN-SEL3-06 | Unidade (`apps/web`, Vitest) | `seo.test.ts` — priorização de `coverUrl`/`logoUrl` em JSON-LD e OG |
| Fluxo ponta a ponta | E2E Playwright | `e2e/tests/identidade-visual.spec.ts` (upload no Portal, recusa de arquivo inválido, exibição no site `/lojas/[slug]`, Backoffice e remoção) |

## 8. Tarefas
- [x] BE domínio `Seller` (`LogoKey`/`CoverKey`, `SetImage`/`RemoveImage`, `SellerErrors.ImageInvalid`)
- [x] BE aplicação (`UploadSellerImageCommand`, `RemoveSellerImageCommand`, DTOs públicos/portal/backoffice, `VisibleSellerRef`, `PublicMenuDto`)
- [x] BE infraestrutura + migração `AddSellerBranding` + endpoints `PUT/DELETE /api/v1/seller/logo` e `/cover` + `DemoData`
- [x] BE testes de integração (`CA-SEL3-01..06` + `SellerIsolationTests`) e arquitetura
- [x] FE regenerar `@mawi-market/api-client` e adicionar chaves `pt-BR` em `@mawi-market/i18n`
- [x] FE Portal (`StoreBranding.tsx`), Site (home + `/lojas/[slug]` + `seo.ts` + `seo.test.ts`), App MAWI (`store/[slug].tsx`) e Backoffice (`SellerReview.tsx`)
- [x] QA teste E2E `identidade-visual.spec.ts` + `dotnet test` + `turbo run lint typecheck test`
- [x] DOCS fechar `SPEC-SEL-003`, `docs/specs/README.md` e `docs/90-roadmap-checklists.md` (pendência de `F1-BE-02`)

## 9. Decisões aprovadas (2026-12-15)
1. **Proporção / dimensões mínimas**: aceita qualquer JPEG/PNG/WebP válido até 5 MB com `object-fit: cover` e texto de orientação (`400×400` para logo e `1200×400` para capa).
2. **Edição durante análise (`in_review`)**: bloqueada em `in_review` e `rejected` (mesma regra de `UpdateProfile`), liberada em `draft`, `changes_requested`, `approved` e `suspended`.
3. **Loja de demonstração (`seed-demo`)**: logo e capa PNG geradas automaticamente em memória para a `Pizzaria Forno da Praça` quando ausentes.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial para aprovação do dono do produto | Antigravity |
| 2026-12-15 | 1.0 | Aprovada pelo dono do produto e implementada (backend, migração `AddSellerBranding`, Portal, Site, App MAWI, Backoffice, `DemoData`, `CA-SEL3-01..06`, Vitest e E2E `identidade-visual.spec.ts`) | Antigravity |
