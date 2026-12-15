# SPEC-WEB-001 — Site indexável (SEO/SSR) e pedido completo pela web

Status: **Aprovada · implementada (v1.0)** (aprovada pelo dono em 2026-12-15)
Módulo: `web` (+ rota pública em `sellers`) · Fase: F2 (F2-WEB-01) · Autor: Antigravity · Data: 2026-12-15
Specs relacionadas: [docs/50 §4](../50-frontend-web-mobile.md), [docs/03 §1](../03-regulatorio.md), [SPEC-CAT-001](SPEC-CAT-001-catalogo.md), [SPEC-ORD-001](SPEC-ORD-001-pedido-delivery.md), [SPEC-PAY-001](SPEC-PAY-001-pagamentos.md), [SPEC-RT-001](SPEC-RT-001-tempo-real-e-push.md)

## 1. Contexto e problema
Hoje o site institucional/público (`apps/web`, porta 3100) tem a página `/lojas/[slug]` renderizada apenas no cliente (`'use client'`), sem SSR real, sem `generateMetadata`, sem Open Graph, sem dados estruturados (`Restaurant`/`Menu`/`BreadcrumbList`), sem `sitemap.xml` e sem `robots.txt`. Além disso, exibe o aviso `"Para pedir, use o app MAWI."`, impedindo o consumidor que chega pelo Google ou por um link compartilhado no WhatsApp de concluir a compra no navegador.

Para o lançamento da F2 na cidade piloto, o site precisa ser **indexável pelos buscadores** (SSR + metadados + JSON-LD + sitemap) e permitir **pedir direto pela web** (desktop e celular), reaproveitando integralmente as APIs de login por celular, endereços, carrinho, checkout, pagamento e acompanhamento em tempo real.

Atores: visitante anônimo (busca e navega cardápios), A02 consumidor (entra por celular e faz pedido pela web).

## 2. Histórias de usuário
- Como **visitante vindo do Google ou WhatsApp**, quero abrir a página da loja e ver imediatamente o cardápio, preços, nota, horário e endereço (sem precisar baixar o app).
- Como **consumidor no computador ou navegador do celular**, quero entrar pelo celular, montar minha sacola com tamanhos e complementos, escolher endereço e forma de pagamento (Pix, cartão ou na entrega) e acompanhar meu pedido em tempo real.
- Como **lojista**, quero que a página da minha loja seja bem indexada no Google com foto, título, descrição, nota e cardápio estruturado.

## 3. Regras de negócio
- **RN-WEB-01** (`docs/50 §4`): Páginas públicas de loja (`/lojas/[slug]`) e listagem (`/`, `/cidades/[slug]`) usam **SSR** no Next.js App Router, entregando HTML completo com título único, `meta description`, `canonical`, Open Graph (com foto de capa do cardápio quando existir) e dados estruturados **JSON-LD** (`Restaurant` + `Menu` + `BreadcrumbList`, e `AggregateRating` quando a loja tiver ≥ 5 avaliações).
- **RN-WEB-02**: Loja inexistente, não aprovada ou em cidade fechada (`RN-SEL-04`, `RN-SEL-08`) responde **HTTP 404** em `/lojas/[slug]` e **nunca** aparece em `GET /api/v1/public/sellers` nem em `/sitemap.xml`.
- **RN-WEB-03** (`docs/03 §1`, Decreto 7.962/2013): A página pública da loja exibe a identificação legal da empresa (**razão social**, **CNPJ formatado** e cidade/bairro/telefone público) de forma clara.
- **RN-WEB-04**: `/robots.txt` permite rastreamento das rotas públicas (`/`, `/lojas/`, `/cidades/`), bloqueia rotas privadas/autenticadas (`/sacola`, `/pedidos`, `/entrar`) e declara a URL do `/sitemap.xml`. O `/sitemap.xml` é gerado dinamicamente a partir das cidades abertas e lojas aprovadas.
- **RN-WEB-05**: O pedido pela web reutiliza as mesmas APIs e regras de negócio do app (`SPEC-ORD-001`, `SPEC-PAY-001`, `SPEC-RT-001`): login por celular com `app = "consumer"`, carrinho de uma loja por vez (`RN-ORD-01`), cotação antes do envio, `Idempotency-Key` no checkout, Pix/cartão/na entrega, atualização em tempo real via `@mawi-market/realtime` (com fallback por polling) e exibição do código de entrega.
- **RN-WEB-06**: Telas responsivas em `xs` (celular, 390 px) e `lg` (desktop, 1280 px), respeitando todos os estados obrigatórios de `docs/50 §6` (carregando, vazio, erro com tentar de novo), textos 100% via `packages/i18n` e zero cores hex fora de `packages/tokens`.

## 4. Critérios de aceite (viram testes)
- **CA-WEB-01**: **Dado** lojas aprovadas em cidade aberta e lojas em rascunho/suspensas/cidade fechada, **quando** `GET /api/v1/public/sellers` é chamado, **então** retorna somente as lojas aprovadas em cidades abertas (com `slug`, `tradeName`, `city`, `state`, `status`).
- **CA-WEB-02**: **Dado** uma loja aprovada com cardápio, **quando** `/lojas/{slug}` é requisitado via HTTP (sem executar JS), **então** o HTML SSR contém status `200`, `<h1>` com o nome da loja, `<title>`, `<meta name="description">`, `<meta property="og:title">`, `<link rel="canonical">`, JSON-LD válido de `Restaurant` (com `hasMenu`/`MenuItem`/`Offer` em `BRL`) e `BreadcrumbList`, além da razão social e CNPJ; slug inexistente retorna HTTP `404`.
- **CA-WEB-03**: **Dado** o site no ar, **quando** `/sitemap.xml` e `/robots.txt` são requisitados, **então** `/sitemap.xml` retorna XML válido listando `/` e as URLs `/lojas/{slug}` das lojas aprovadas, e `/robots.txt` bloqueia `/sacola`, `/pedidos`, `/entrar` e aponta para `sitemap.xml`.
- **CA-WEB-04**: **Dado** um visitante na página `/lojas/pizzaria-forno-da-praca-11e001` (desktop e mobile), **quando** entra por celular em `/entrar`, escolhe tamanho/complemento, adiciona à sacola, seleciona endereço e pagamento em `/sacola` e finaliza o pedido, **então** o pedido é criado e o acompanhamento em `/pedidos/{id}` exibe status, código de entrega e atualização em tempo real.
- **CA-WEB-05**: **Dado** uma página de loja renderizada, **então** cumpre os requisitos de SEO (`lang="pt-BR"`, `viewport`, título e descrição únicos, canonical, `alt` nas imagens, headings hierárquicos, JSON-LD válido, links rastreáveis) atingindo pontuação SEO ≥ 90.

## 5. Fora do escopo
- Páginas de anúncios e categorias do Desapega (`/{cidade}/{categoria}`, `/{cidade}/anuncio/...`) — F4 (`F4-WEB-01`).
- Páginas de produto de varejo (`Product` schema) e busca com Typesense — F3 (`F3-WEB-01`, ADR-003).
- BFF com cookie HttpOnly em produção (mantemos o `AuthSession` de consumidor existente no `@mawi-market/api-client`, igual ao Portal e Backoffice, deixando a troca para cookie para hardening de produção F0-OP-04).
- Login com Google/Apple — Etapa 7 (`SPEC-IDN-002`).

## 6. Plano técnico

### 6.1 Domínio e Backend (`sellers`)
- Nenhuma tabela nova ou migração necessária.
- Enriquecer `PublicSellerDto` com `LegalName` e `Cnpj` (formatado `00.000.000/0000-00` para atender Decreto 7.962/2013 em `RN-WEB-03`).
- Adicionar `ListPublicSellersQuery(string? City, string? State)` em `Mawi.Market.Modules.Sellers.Application`: lista lojas `Approved` cujas cidades estão `Open` no módulo `geo`, retornando `PublicSellerCardDto(Slug, TradeName, District, City, State, Status)`.

### 6.2 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| GET | `/api/v1/public/sellers` | público | sellers | — | 200 `PublicSellerCardDto[]` (cache curto) |
| GET | `/api/v1/public/sellers/{slug}` | público | sellers | — | 200 `PublicSellerDto` (com `legalName`, `cnpj`) |

*(Todas as demais rotas usadas pelo site — OTP, endereços, carrinho, checkout, pagamento, pedidos, SignalR — já existem e são reaproveitadas.)*

### 6.3 Frontend (`apps/web`)
- Dependência adicionada em `apps/web/package.json`: `@mawi-market/realtime` (`workspace:*`).
- Helper server-side `apps/web/src/lib/server-api.ts` (usa `MARKET_API_URL ?? NEXT_PUBLIC_MARKET_API_URL ?? 'http://localhost:5180'`, `cache: 'no-store'` ou `next: { revalidate: 30 }` para SSR) + `apps/web/src/lib/seo.ts` (builders puros de JSON-LD `Restaurant`, `Menu`, `BreadcrumbList`, testáveis com Vitest!).
- Contexto de sessão do consumidor em `apps/web/src/app/WebSession.tsx` (envelopando `usePhoneSession({ app: 'consumer', apiUrl })` + `WebHeader` responsivo com link para **Início**, **Sacola** com contador, **Meus pedidos** e **Entrar/Sair**).
- Rotas no `apps/web/src/app/`:
  - `layout.tsx`: `metadataBase`, template de título (`%s | MAWI`), `description` padrão, `WebHeader`.
  - `page.tsx` (SSR): Home com verticais + seção **Lojas disponíveis** listando links reais `<Link href="/lojas/{slug}">` vindos de `/api/v1/public/sellers`.
  - `lojas/[slug]/page.tsx` (SSR): `generateMetadata` (title, description, canonical, Open Graph + foto, Twitter card), JSON-LD `<script type="application/ld+json">` (`Restaurant` + `Menu` + `BreadcrumbList`), `notFound()` se 404, identificação legal (razão social + CNPJ), e componente cliente `StoreMenuClient.tsx` com seletor de tamanho/meio a meio/complementos, botão **Adicionar**, conflito de sacola (`replaceCart`) e avaliações.
  - `entrar/page.tsx`: login por telefone (`PhoneLoginCard`) com redirecionamento seguro para `?next=` após login.
  - `sacola/page.tsx`: revisão dos itens da sacola, escolha ou cadastro rápido de endereço (com CEP), cotação (`quoteCheckout`), escolha de forma de pagamento (`Pix`, `Cartão`, `Na entrega`) e botão **Fazer pedido**.
  - `pedidos/page.tsx` e `pedidos/[id]/page.tsx`: lista de pedidos do consumidor e acompanhamento em tempo real (`useRealtime` + fallback), Pix copia e cola (+ botão dev `Simular pagamento`), cartão (`tok_approved`), código de entrega, cancelamento, troca de item e avaliação pós-entrega.
  - `sitemap.ts`: gera `/sitemap.xml` dinâmico (home + todas as lojas aprovadas).
  - `robots.ts`: gera `/robots.txt` liberando públicas, bloqueando `/sacola`, `/pedidos`, `/entrar` e declarando `/sitemap.xml`.

### 6.4 Segurança e LGPD
- `GET /api/v1/public/sellers` nunca expõe dados internos, chave Pix, e-mail de membros ou lojas não aprovadas.
- JSON-LD escapado contra `</script>` (`JSON.stringify(...).replace(/</g, '\\u003c')`).
- Parâmetro `?next=` no `/entrar` aceita apenas caminhos relativos internos começando com `/` (evita open redirect).

### 6.5 Observabilidade
- `GET /api/v1/public/sellers` usa rate limiting público (`WebComposition.PublicRateLimit`) e cache de saída (`PublicCache.Short`).

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| CA-WEB-01 | Integração (.NET) | `CA_WEB_01_Listagem_publica_de_lojas_filtra_aprovadas_em_cidade_aberta` |
| RN-WEB-01/03 | Unidade (Vitest) | `apps/web/src/lib/seo.test.ts` (JSON-LD `Restaurant`/`Menu`/`BreadcrumbList`, escape XSS e CNPJ) |
| CA-WEB-02..05 | E2E (Playwright desktop + mobile) | `e2e/tests/pedido-web.spec.ts` (SSR HTML + metatags + JSON-LD + 404 + `/sitemap.xml` + `/robots.txt` + pedido completo pela web) |

## 8. Tarefas
- [x] BE `GET /api/v1/public/sellers` + `legalName`/`cnpj` em `PublicSellerDto` + teste `CA_WEB_01`
- [x] FE regenerar `packages/api-client`, adicionar textos pt-BR em `packages/i18n`, criar helpers SSR/SEO + testes Vitest
- [x] FE converter `/` e `/lojas/[slug]` para SSR com `generateMetadata`, Open Graph, JSON-LD, `sitemap.ts` e `robots.ts`
- [x] FE implementar `WebSession`, `WebHeader`, `/entrar`, compra na página da loja, `/sacola` e `/pedidos/[id]` em tempo real
- [x] QA E2E `e2e/tests/pedido-web.spec.ts` (desktop e mobile) + `dotnet test` + `turbo run lint typecheck test`

## 9. Decisões aprovadas (2026-12-15)
1. **URL canônica das lojas na F2**: mantida em `/lojas/[slug]`; URLs por categoria/anúncio (`/{cidade}/{categoria}`, `/{cidade}/anuncio/...`) ficam para a F4 (Desapega).
2. **Identificação legal na página pública (Decreto 7.962/2013)**: razão social e CNPJ formatado expostos em `PublicSellerDto` e exibidos no rodapé da página da loja e no JSON-LD.
3. **Login ao comprar pelo site**: visitante não logado é redirecionado para `/entrar?next=/lojas/{slug}` ao clicar em **Adicionar**, retornando automaticamente à loja após entrar (reaproveitando o carrinho real da API).
4. **Critério de SEO ≥ 90**: coberto automaticamente via Vitest (`seo.test.ts`) e E2E (`pedido-web.spec.ts`) validando SSR HTML, 200/404, `lang="pt-BR"`, `viewport`, título/descrição, `canonical`, Open Graph, JSON-LD (`Restaurant` + `Menu` + `BreadcrumbList`), `robots.txt` e `sitemap.xml`.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial para aprovação | Antigravity |
| 2026-12-15 | 1.0 | Aprovada pelo dono e implementada: `GET /api/v1/public/sellers`, `legalName`/`cnpj` em `PublicSellerDto`, home e `/lojas/[slug]` em SSR com `generateMetadata` + Open Graph + JSON-LD, `sitemap.xml`, `robots.txt`, login/sacola/checkout/acompanhamento em tempo real no `apps/web`, Vitest `seo.test.ts`, `CA_WEB_01` e E2E `pedido-web.spec.ts` (mobile WebKit e desktop Chrome) | Antigravity |
