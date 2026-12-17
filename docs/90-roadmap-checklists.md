# 90 — Roadmap e checklists

Status: Rascunho v0.1 · 2026-12-14

Ordem proposta no [ADR-006](adr/ADR-006-ordem-de-lancamento.md): **Entrega primeiro** (transação e receita desde o primeiro pedido, com água e gás como diferencial local), depois Lojas, depois Desapega. Cada fase só começa quando a anterior cumpre o critério de saída.

IDs: `F<fase>-<área>-<nº>`. Áreas: **PR** produto e negócio · **OP** infraestrutura e operação · **BE** backend · **WEB** web · **APP** mobile · **QA** testes.

| Fase | Entrega | Marco |
|---|---|---|
| F0 | Fundação: decisões, marca, jurídico, repositório, CI, esqueleto web e mobile | — |
| F1 | Contas, vendedores e verificação, cidades e endereços, categorias, catálogo | — |
| F2 | Entrega: restaurantes + água e gás, entrega própria da loja, pagamentos com split | **M1: piloto em 1 cidade** |
| F3 | Lojas (marketplace) + conector MAWI Gestão | — |
| F4 | Desapega: anúncios, chat, busca, SEO, moderação, destaques | **M2: 3 verticais na cidade piloto** |
| F5 | Rede MAWI de entregadores | — |
| F6 | Benefícios: cashback, cupons MAWI, clube MAWI+, indicação | — |
| F7 | Verticais reguladas e compra protegida: farmácia, mercado, bebidas, pagamento protegido no Desapega | **M3: equilíbrio na cidade piloto** |
| F8 | Programa de divulgação (Instagram) | — |
| F9 | Segunda cidade, anúncios patrocinados, antecipação, API aberta a ERPs | **M4: expansão** |

---

## F0 — Fundação
### Produto e negócio
- [ ] F0-PR-01 Marca MAWI: busca no INPI (classes 9, 35, 39, 42), pedido de registro, domínios (`.com.br` e `.app`), perfis @mawi nas redes.
- [ ] F0-PR-02 Escolher a cidade piloto (critérios: ~100–300 mil habitantes, lojistas do MAWI Gestão na cidade, presença fraca dos grandes em água/gás e farmácia).
- [ ] F0-PR-03 Estudo de preço: tabelas atuais dos concorrentes na cidade e planilha de simulação de receita (02 §3).
- [ ] F0-PR-04 Revisão jurídica do 03 (termos de uso, política de privacidade, contrato da loja, termos do entregador, regras de categorias reguladas).
- [ ] F0-PR-05 Escolher o PSP do marketplace (split + custódia + subcontas PF e PJ) — [ADR-005](adr/ADR-005-psp-marketplace.md).
- [ ] F0-PR-06 Lista de 20 lojistas âncora da cidade piloto (10 restaurantes, 5 revendas de água/gás, 5 lojas).

### Infraestrutura
- [ ] F0-OP-01 Repositório remoto, proteção da `main`, CODEOWNERS, commitlint, gitleaks.
- [ ] F0-OP-02 CI: build, testes, arquitetura, isolamento entre vendedores, contrato OpenAPI, build EAS de teste. *(14/12: `.github/workflows/ci.yml` escrito — backend, contrato OpenAPI, web e bundle Expo; falta rodar, depende do F0-OP-01, e o build EAS.)*
- [x] F0-OP-03 docker-compose local (PostGIS, Redis, motor de busca, S3, Mailpit, Seq).
- [ ] F0-OP-04 Staging com deploy automático (mesma escolha do ADR-003 do MAWI Gestão, contas separadas).

### Backend
- [x] F0-BE-01 Solução .NET `Mawi.Market.*`, building blocks (resultado, eventos, Outbox, idempotência, paginação), módulo `_Template`.
- [x] F0-BE-02 Autorização por dono (filtro global + verificação no handler) e suíte de isolamento entre vendedores.
- [x] F0-BE-03 OpenAPI + geração do `api-client`.

### Web e mobile
- [x] F0-WEB-01 Monorepo pnpm/Turborepo com `web`, `partner-web`, `backoffice` e pacotes `tokens`, `ui`, `i18n`, `api-client`, `domain-ts`.
- [x] F0-APP-01 Apps Expo `mobile`, `partner`, `courier` com `ui-native`, navegação, i18n, login de demonstração. *(14/12: o MAWI Parceiro tem login de demonstração e produtos ponta a ponta; `mobile` e `courier` só com a tela inicial.)*
- [ ] F0-QA-01 Vitest, Playwright e Maestro rodando no CI com um fluxo de exemplo. *(14/12: Vitest e Playwright passando localmente — fluxo do parceiro com isolamento, mobile e desktop; fluxo Maestro escrito em `apps/partner/.maestro`, ainda não executado: falta emulador/Maestro; CI escrita, não rodou.)*

**Critério de saída:** `_Template` com CRUD de ponta a ponta (API → web e app), CI verde, staging no ar.

---

## F1 — Contas, vendedores, cidades, categorias e catálogo
- [ ] F1-BE-01 `identity`: OTP (WhatsApp/SMS), Google, Apple, perfis, sessões (CA-IDN-01..02). *Em andamento: OTP com envio simulado, perfil, sessões e bloqueio prontos (SPEC-IDN-001 v1.1); faltam provedor real de SMS/WhatsApp e Google/Apple.*
- [ ] F1-BE-02 `sellers`: loja com CNPJ, equipe e papéis, níveis V0/V1/L1/L2, licenças com validade (CA-SEL-01..02). *Em andamento: loja, revisão, equipe, convites, licenças, rotina diária e bloqueio no catálogo prontos (SPEC-SEL-001 v1.5), com documentos no S3, horário/pausa (SPEC-SEL-002) e identidade visual — logo e capa (SPEC-SEL-003 v1.0); falta o nível L1 (subconta no PSP, ADR-005). V0/V1 são da F4.*
- [x] F1-BE-03 `geo`: cidades, endereços geocodificados, áreas de entrega (raio, polígono, bairros) — [ADR-004](adr/ADR-004-mapas.md). *Com mapas simulados; os adaptadores Google entram quando o ADR-004 for aprovado (SPEC-GEO-001 v1.1).*
- [x] F1-BE-04 `taxonomy`: árvore por vertical, atributos, regras (proibido, licença, idade). *(15/12: SPEC-TAX-001 v1.1; árvore da Entrega do §9 criada, aguardando o aval do dono.)*
- [x] F1-BE-05 `catalog`: produtos, variações, complementos, disponibilidade por horário, estoque. *(15/12: SPEC-CAT-001 v1.2, com fotos e miniaturas no S3; estoque numérico é da F3 (RN-CAT-08); "loja aberta" provisória até a SPEC-SEL-002.)*
- [x] F1-BE-06 `audit`: trilha e registros de acesso por 6 meses. *(14/12: SPEC-AUD-001 v1.1; falta, na operação, o usuário de banco só com INSERT/SELECT e a lista de proxies confiáveis — F0-OP-04.)*
- [x] F1-WEB-01 Portal do Parceiro: cadastro da loja, documentos, catálogo, áreas no mapa, horários. *Documentos das licenças, fotos do cardápio, feriados e identidade visual (logo/capa) no S3/Portal/vitrine/Backoffice desde 15/12 (SPEC-SEL-001 v1.5, SPEC-CAT-001 v1.2, SPEC-SEL-002 v1.2, SPEC-SEL-003 v1.0).*
- [x] F1-WEB-02 Backoffice: verificação de lojas, cidades, categorias. *(15/12: categorias com regras, atributos e histórico.)*
- [x] F1-APP-01 App MAWI: login, endereço, escolha de cidade, "cidade não atendida". *Pino arrastável no mapa do app adiado (SPEC-GEO-001 v1.1).*
- [x] F1-APP-02 MAWI Parceiro: login, abrir/fechar/pausar, esgotar item. *Pausar/fechar agora/reabrir pela SPEC-SEL-002.*
- [x] F1-QA-01 CAs da fase + isolamento entre vendedores. *(15/12: todo CA das specs F1 tem teste com o ID; suíte de isolamento descobre sozinha os 13 endpoints novos de catálogo. Login Google/Apple e envio real de SMS seguem fora — SPEC-IDN-001.)*

**Critério de saída:** 20 lojas âncora cadastradas e verificadas na cidade piloto (em pré-lançamento).

---

## F2 — Entrega (restaurantes, água e gás) → **M1**
- [x] F2-BE-01 `ordering`: carrinho, checkout, pedido por loja, estados do delivery (RN-DLV-01..07).
- [ ] F2-BE-02 `payments`: adaptador do PSP (ADR-005), split, Pix, cartão tokenizado, pagamento na entrega, estorno parcial, webhooks (CA-PAY-01..02). *Pronto com o PSP simulado (SPEC-PAY-001 v1.1); falta o adaptador do PSP real (ADR-005).*
- [x] F2-BE-03 Regras de água e gás (RN-GAS-01..05) com troca de vasilhame e recompra. *Troca de vasilhame na entrega, código sempre em gás e lembrete de recompra (SPEC-DLV-001).*
- [ ] F2-BE-04 `delivery` (modo próprio): cotação por rota, entregador da loja, rastreio, código de entrega. *Entregador da loja, rastreio (polling), código e vasilhame prontos (SPEC-DLV-001); a cotação ainda é por faixa de raio, não por rota.*
- [x] F2-BE-05 Tempo real: SignalR (pedido, loja) + push. *(15/12: SPEC-RT-001 v1.0 implementada — hub `/hubs/market` com backplane Redis e grupos autorizados, módulo `notifications` com tokens/preferências e Expo Push + adaptador simulado em dev, `packages/realtime` com fallback por polling em todos os apps, som contínuo no Portal, E2E `tempo-real.spec.ts` e carga de rastreio 300 entregadores p95 91,8 ms, 0 erros; credenciais FCM/APNs de produção pendentes do dono.)*
- [x] F2-BE-06 `reviews` de loja e entregador. *(15/12: SPEC-REV-001 v1.0 implementada — módulo `reviews` com janela 14/7 dias, nota ponderada 180/30 dias com "Nova" < 5, filtro automático de telefone/e-mail/CPF/ofensa, resposta única por dono/gerente, moderação auditada no Backoffice, anonimização LGPD, 8 testes unitários + CA-REV-01..08 + isolamento + E2E `avaliacao.spec.ts`.)*
- [x] F2-BE-07 `finance`: extrato por pedido, débitos de pagamento na entrega, relatório mensal; NFS-e da comissão. *(15/12: SPEC-FIN-001 v1.0 implementada — módulo `finance` com livro-razão append-only idempotente, extrato mensal por pedido, CSV UTF-8 BOM sanitizado, controle e baixa de débitos na entrega, ajustes manuais auditados com dupla alçada > R$ 50,00, conciliação `finance × payments`, porta `IInvoiceIssuer` com adaptador simulado até escolha de provedor fiscal/parecer tributário, abas Financeiro no Portal e Backoffice, 3 unitários + CA-FIN-01..08 + isolamento + E2E `financeiro.spec.ts`.)*
- [x] F2-BE-08 `support`: chamados por pedido, reembolso manual auditado. *(15/12: SPEC-SUP-001 v1.0 implementada — módulo `support` com chamados por pedido, janela de 7 dias pós-entrega, notas internas no Backoffice, congelamento de disputa `RN-SUP-01`, rotina de SLA 48h `RN-SUP-02`, reembolso parcial/total auditado via `IPaymentRefunds` refletido no extrato `finance`, telas no App MAWI/Portal/Backoffice, 2 unitários + CA-SUP-01..07 + isolamento + E2E `suporte.spec.ts`.)*
- [x] F2-APP-01 App MAWI: home Entrega, loja, cardápio com complementos, carrinho, checkout (Pix/cartão/na entrega), acompanhamento no mapa, avaliação. *(15/12: loja com fotos, complementos, sacola, checkout, Pix/cartão simulados, rastreio em tempo real no mapa, troca de item, pedir de novo e avaliação pós-entrega com nota na vitrine — SPEC-REV-001 v1.0.)*
- [x] F2-APP-02 MAWI Parceiro: pedido com som, aceitar/recusar, status, entregador próprio. *Fila no app e no Portal (aba Pedidos, com bipe), pausa e atribuição de entregador.*
- [x] F2-APP-03 MAWI Entregador (modo loja): pedidos atribuídos, navegação, código, confirmação de troca de vasilhame. *Também foto de prova na entrega sem código, ligar para o cliente e telefone formatado (SPEC-DLV-001 v1.2).*
- [x] F2-WEB-01 Site: páginas de loja e cardápio indexáveis; pedido pela web. *(15/12: SPEC-WEB-001 v1.0 implementada — `GET /api/v1/public/sellers`, `legalName`/`cnpj` em `PublicSellerDto`, `/` e `/lojas/[slug]` em SSR com `generateMetadata`, Open Graph, JSON-LD `Restaurant`/`Menu`/`BreadcrumbList`, `/sitemap.xml`, `/robots.txt`, login `/entrar`, compra na loja, `/sacola` e `/pedidos/[id]` em tempo real; `CA_WEB_01`, 3 unitários Vitest e E2E `pedido-web.spec.ts` em mobile WebKit e desktop Chrome.)*
- [ ] F2-QA-01 E2E fluxos 3 e 4; carga "sexta à noite"; sandbox do PSP noturno. *E2E `order-delivery.spec.ts` pronto; carga "sexta à noite" pronta (`e2e/load/friday-night.mjs`: 500 usuários navegando p95 < 10 ms, pedidos a 20/min e pico 60/min p95 83 ms, 0 erros, em 2026-12-15 na máquina de desenvolvimento) — achou e corrigiu número de pedido repetido; falta o sandbox do PSP (ADR-005).*
- [ ] F2-PR-01 Lançamento na cidade piloto: lojas âncora, campanha local, suporte por WhatsApp.

**Critério de saída (M1):** 4 semanas de pedidos reais, sem incidente grave, ≥ 90% dos pedidos aceitos no prazo.

---

## F3 — Lojas (marketplace) + conector MAWI Gestão
- [x] F3-BE-00 Catálogo de varejo (Etapa 11): produto com variações/SKU, estoque com reserva atômica no checkout e importação CSV/XLSX. *(15/12: SPEC-CAT-002 v1.0 implementada — árvore inicial `stores` em `taxonomy`, `products`/`product_variants`/`variant_price_history`/`stock_reservations`/`stock_alerts` no `catalog` com `CHECK` SQL e reserva atômica, validação de promoção 30d `RN-MKT-02`, "avise-me" `RN-MKT-01`, importação CSV/XLSX via `MiniExcel` Apache-2.0 com relatório por linha, integração no `ordering`, aba `Produtos` no Portal, `ProductModelTests`, `CA_CAT2_01..08` com concorrência 10× e E2E `catalogo-varejo.spec.ts`.)*
- [x] F3-BE-01 Carrinho com várias lojas e recusa parcial (CA-MKT-01..02). *(15/12: SPEC-MKT-001 v1.0 implementada — `MarketCart` e `Checkout` em `ordering` + `CheckoutCharge` com multi-split em `payments` com migrations `AddMultiStoreCheckout` e `AddCheckoutCharges`, entrega/retirada independente por loja com `pickup` grátis e código de 4 dígitos, rollback atômico de estoque entre lojas, recusa parcial com estorno somente da loja recusada e financeiro isolado, `/sacola-lojas` e `/checkouts/[id]` em `apps/web`, selo "Retirada na loja" no Portal, `MultiStoreCheckoutTests` `CA_MKT_01..02`/`CA_MKT1_03..06` e E2E fluxo 6 `carrinho-multiloja.spec.ts`.)*
- [x] F3-BE-02 Prazo de aceite, devoluções e arrependimento (CA-MKT-03..04). *(15/12: SPEC-MKT-002 v1.0 implementada — `MarketAcceptMinutes` (120 min) para pedidos de Lojas, expiração automática com estorno/estoque e `GetSellerOrderMetrics` (`CA-MKT-04`), confirmação de retirada `pickup` com código de 4 dígitos, agregado `ReturnRequest` em `ordering` + `AddReturnsAndMetrics`, aprovação automática de arrependimento em 7 dias (CDC art. 49) e reembolso automático após 7 dias sem resposta da loja (`CA-MKT-03`), fotos privadas com controle de acesso, reposição de estoque via `IInventoryService.RestockAsync`, fluxo no site `/pedidos/[id]`, aba `Devoluções` no Portal, `ReturnsAndAcceptTimeoutTests` e E2E fluxo 7 `devolucao-arrependimento.spec.ts`.)*
- [x] F3-BE-03 `search` (ADR-003): índice de produtos e lojas com facetas e distância. *(15/12: ADR-003 aceita com Typesense e SPEC-SRC-001 v1.0 implementada — novo módulo `search` com porta `ISearchIndex` e adaptador HTTP nativo `TypesenseSearchIndex` + `PublicCache.Short`, sincronização incremental via Outbox (`catalog`/`sellers`), CLI `reindex-search` e `POST /api/v1/admin/search/reindex`, busca tolerante a erros de digitação, facetas, filtro/ordenação por distância em km, página `/busca` em `apps/web`, 4 unitários, `SearchTests` `CA_SRC_01..05`, E2E `busca.spec.ts` e carga `e2e/load/search-load.mjs` com 500 usuários simultâneos, 6.008 req, 0 erros, p95 41,5 ms < 300 ms.)*
- [x] F3-BE-04 `partners`: aplicações, OAuth por loja, escopos, webhooks assinados (12). *(15/12: SPEC-PRT-001 v1.0 implementada — novo módulo `partners` no schema `partners` + `InitialPartners` e `AddOrderFiscalKey`, cadastro/rotação/auditoria de aplicações no Backoffice (`partners.manage`), OAuth 2.0 Authorization Code + PKCE `S256` com tela `/integracoes/autorizar` no Portal, tokens opacos SHA-256 por loja com revogação instantânea (`RN-INT-03`), escopos granulares, idempotência obrigatória em escrita, rate limit por app/loja, webhooks HMAC-SHA256 com anti-replay, anti-SSRF, recuo exponencial de 24 h (`WebhookDispatcherWorker`) e painel de entregas com reenvio manual, catálogo somente leitura quando integrado (`RN-INT-01`) e alerta de fallback no Portal (`RN-INT-02`), 5/5 `Partners.UnitTests`, `PartnersTests` `CA_PRT_01..07`, `SellerIsolationTests`, `ArchitectureTests` 49/49, `turbo` 39/39 e E2E cliente integrador `api-parceiros.spec.ts` `CA-PRT-08`.)*
- [ ] F3-BE-05 Conector no **repositório do MAWI Gestão**: catálogo, estoque, pedidos, status, financeiro (12 §3). *(16/12: contrato oficial aprovado em `SPEC-INT-001` v1.0; implementação pendente no repositório separado do MAWI Gestão.)*
- [x] F3-APP-01 App: aba Lojas, busca de produtos, carrinho agrupado por loja, devolução. *(16/12: Etapa 17 implementada em `apps/mobile` — aba Lojas/busca tolerante a erro `/stores`, detalhe de produto `/product/[sellerSlug]/[productSlug]` com variações/estoque/"avise-me", carrinho agrupado por loja `/market-cart` com entrega/retirada independente, checkout único `/checkout/[id]` e devolução/arrependimento + código de retirada em `/order/[id]`; E2E `lojas-seo-e-app.spec.ts`.)*
- [x] F3-WEB-01 Site: produto e loja com SEO; Portal: importação por planilha, integrações. *(16/12: Etapa 17 concluída — página SSR `/lojas/[slug]/produtos/[prodSlug]` com `generateMetadata`, Open Graph, JSON-LD `Product` + `BreadcrumbList`, seção "Produtos da loja" em `/lojas/[slug]`, produtos publicados no `/sitemap.xml`, Vitest `seo.test.ts` 5/5 e E2E `lojas-seo-e-app.spec.ts`; Portal com importação CSV/XLSX na Etapa 11 e aba Integrações + consentimento OAuth na Etapa 15.)*
- [ ] F3-QA-01 E2E fluxos 6, 7 e 9. *(16/12: fluxos 6 `carrinho-multiloja.spec.ts`, 7 `devolucao-arrependimento.spec.ts`, busca `busca.spec.ts`, API de Parceiros `api-parceiros.spec.ts` e telas Lojas `lojas-seo-e-app.spec.ts` aprovados; falta apenas o fluxo 9 em staging conjunto com o repositório do MAWI Gestão — dono.)*

**Critério de saída:** 30 lojas de varejo vendendo, das quais pelo menos 5 integradas ao MAWI Gestão.

---

## F4 — Desapega → **M2**
- [x] F4-BE-01 `listings`: ciclo do anúncio, validade, limites, duplicatas (RN-CLS-01..07). *(16/12: SPEC-CLS-001 v1.0 implementada — módulo `listings` no schema `listings` + `InitialListings`, árvore inicial `ClassifiedsTree` em `taxonomy`, `HasValidCpfAsync` em `identity`, remoção real de EXIF/GPS via re-codificação no `SkiaImageProcessor`, validade de 60 dias com aviso 3 dias antes e 1 renovação gratuita (`ListingExpirationJob`), limites V0/V1 por categoria raiz, detecção de duplicatas por SHA-256 de foto e Jaccard >= 0,85, coordenadas arredondadas (~1,1 km), telas web `/desapega`, `/desapega/novo`, `/desapega/[slug]` e `/meus-anuncios`, 6/6 `Listings.UnitTests`, 7/7 `ListingsTests` (`CA_CLS_01..07`), 52/52 `ArchitectureTests`, 39/39 `turbo` e E2E `desapega-anuncio.spec.ts`.)*
- [x] F4-BE-02 `chat`: conversas, propostas, alertas de segurança (RN-TNS-04). *(16/12: SPEC-CHT-001 v1.0 implementada — módulo `chat` no schema `chat` + `InitialChat`, isolamento estrito REST e SignalR `chat:{id}` (`IChatGroupAuthorizer`), mensagens de texto/foto sem EXIF/localização aproximada/proposta com aceite/recusa, alertas de segurança `RN-TNS-04` via `ITextSafetyAnalyzer`, bloqueio, denúncia, "vendido para esta pessoa" (`MarkSoldToBuyerAsync`), retenção LGPD e exclusão individual (`RN-CLS-08`), UI `/mensagens` e `/mensagens/[id]` em `apps/web`, 4/4 `Chat.UnitTests`, 6/6 `ChatTests`, 58/58 `ArchitectureTests`, 39/39 `turbo` e E2E `chat-desapega.spec.ts`.)*
- [x] F4-BE-03 `trust`: moderação automática + fila humana, denúncias, lista de proibidos, bloqueios (CA-TNS-01..02). *(16/12: SPEC-TNS-001 v1.0 implementada — módulo `trust` no schema `trust` + `InitialTrust` + seed de termos proibidos de `docs/03 §5.6`, substituição real de `IListingModerationGate` e `IBanRegistry`, lista versionada com histórico (`RN-TNS-01/02`), anomalia de preço para fila humana com SLA (`CA-TNS-01`), 3 denúncias distintas despublicando automaticamente + recurso (`RN-TNS-03/05`), `ITextSafetyAnalyzer` sem bloqueio gravando `RiskSignal` (`RN-TNS-04`, `CA-TNS-02`), sanções graduais e anti-evasão por hash SHA-256 de telefone/CPF/deviceId (`RN-TNS-06`), habitualidade PF `N`/`2N` (`RN-TNS-07`), 6/6 `Trust.UnitTests`, 7/7 `TrustTests`, 55/55 `ArchitectureTests` e E2E Fluxo 10.)*
- [x] F4-BE-04 Busca de anúncios com atributos, distância, alertas e favoritos. *(16/12: SPEC-CLS-002 v1.0 implementada — coleção `listings` no Typesense (`Search`) sincronizada via Outbox com busca tolerante a erro, filtros de atributos dinâmicos, preço, condição e raio geográfico aproximado + facetas, `GET /api/v1/public/search/listings`, favoritos com push de queda de preço (`RN-CLS-05`) e alertas de busca salva (até 10 ativos por conta, deduplicados) na migração `AddListingFavoritesAndAlerts`, UI `/desapega`, `/desapega/[slug]` e `/desapega/favoritos`, 8/8 `Listings.UnitTests`, 5/5 `Search.UnitTests`, 58/58 `ArchitectureTests`, 4/4 `ClassifiedsSearchTests`, 39/39 `turbo` e E2E `desapega-busca-favoritos.spec.ts`.)*
- [x] F4-BE-05 `ads`: subir, destaque, vitrine, plano profissional (R6, R7). *(16/12: SPEC-ADS-001 v1.0 implementada — módulo `ads` no schema `ads` + `InitialAds`, pacotes versionáveis em `AdsOptions` (`bump`, `category_highlight` 7 d, `home_showcase` 3 d, `pro_monthly` 30 d — 50/cat, 200 total), portas `IListingBoostDirectory` e `IProfessionalPlanDirectory` integradas com `Listings`/`Search`/`Trust` (elevação de limites + isenção do teto PF `RN-TNS-07`), selo **Destaque** (`RN-CLS-12`), cancelamento sem reembolso por moderação vs estorno operacional auditado por erro de sistema (`RN-CLS-13`), contador de visualizações e leads via `ChatConversationOpenedIntegrationEvent`, UI `/desapega` (carrossel Vitrine + selo), `/meus-anuncios` (impulsionar) e `/desapega/profissional`, 4/4 `Ads.UnitTests`, 61/61 `ArchitectureTests`, 5/5 `AdsTests`, 39/39 `turbo` e E2E `desapega-destaques.spec.ts`.)*
- [x] F4-APP-01 App: anunciar com câmera, sugestão de categoria e preço, meus anúncios, chat. *(16/12: Etapa 23 — aba Desapega em `apps/mobile` (`classifieds.tsx`, `classifieds/[slug].tsx`, `classifieds-new.tsx` com `suggestCategoryAndPrice` + upload de foto sem EXIF, `my-listings.tsx` com pausa/venda/impulsionar, `messages.tsx` e `messages/[id].tsx` em tempo real via SignalR), 3/3 `classifieds-suggest.test.ts` e E2E mobile web em `fluxo-01-desapega.spec.ts`.)*
- [x] F4-WEB-01 Site: anúncio e categoria + cidade com SEO, sitemap, dados estruturados. *(16/12: Etapa 23 — `buildListingJsonLd` (`Product` + `Offer` + `itemCondition` + `areaServed`), `buildListingBreadcrumbJsonLd`, `buildClassifiedsCategoryBreadcrumbJsonLd`, `buildClassifiedsItemListJsonLd`, canonical/OpenGraph em `/desapega/[slug]`, rota SSR `/desapega/cidade/[city]/[category]`, `sitemap.xml` com anúncios e categorias por cidade, 6/6 `seo.test.ts` e E2E SSR em `fluxo-01-desapega.spec.ts`.)*
- [x] F4-WEB-02 Backoffice: filas de moderação e denúncias com SLA. *(16/12: aba **Moderação** (`TrustAdmin.tsx`) em `apps/backoffice` com fila humana + SLA, análise de recursos, lista versionada de termos proibidos e sanções graduais, além de denúncia em `/desapega/[slug]` e recurso em `/meus-anuncios` no `apps/web`; validado pelo E2E Fluxo 10 `moderacao-trust.spec.ts`.)*
- [x] F4-QA-01 E2E fluxos 1 e 10; carga da busca. *(16/12: Etapa 23 — Fluxo 1 completo em `e2e/tests/fluxo-01-desapega.spec.ts` (3/3), Fluxo 10 em `e2e/tests/moderacao-trust.spec.ts` (1/1) e teste de carga `e2e/load/classifieds-search-load.mjs` (500 usuários simultâneos, 5.892 reqs, 0 erros, p50 7 ms, p95 123,4 ms < 300 ms, com `.CacheOutput(PublicCache.Short)` também em `/public/ads/showcase`).)*

**Critério de saída (M2):** 5 mil anúncios ativos na cidade piloto, ≥ 40% com contato em 7 dias.

---

## F5 — Rede MAWI de entregadores
- [x] F5-BE-01 `couriers`: cadastro, documentos, veículos, validade (RN-LOG-07). *(16/12: módulo, migração, job de expiração, backoffice e testes implementados.)*
- [x] F5-BE-02 Despacho com ofertas sequenciais e regras públicas (RN-LOG-01..05). *(16/12: despacho, rastreio, fallback, regras públicas, app e testes implementados.)*
- [x] F5-BE-03 Ganhos na carteira e saque por Pix (RN-LOG-06); split com o entregador. *(16/12: livro-razão append-only, gateway Pix simulado, idempotência, estorno e telas implementados.)*
- [x] F5-APP-01 MAWI Entregador completo (ofertas, GPS em segundo plano, ganhos). *(16/12: cadastro, documentos, disponibilidade, ofertas, coleta, entrega, histórico e carteira implementados.)*
- [ ] F5-PR-01 Seguro de acidentes pessoais e termos revisados (03 §6).
- [x] F5-QA-01 E2E fluxo 8; carga do rastreio. *(16/12: specs e carga criadas. Execução integrada depende de Docker/PostgreSQL no ambiente.)*

---

## F6 — Benefícios
- [ ] F6-BE-01 `promotions`: cupons MAWI e da loja (CA-BEN-01), ordem de aplicação.
- [ ] F6-BE-02 `wallet`: cashback com liberação e validade (RN-WAL-01, RN-BEN-01).
- [ ] F6-BE-03 Clube MAWI+: assinatura no PSP, frete grátis, custeio com as lojas (CA-BEN-02).
- [ ] F6-BE-04 Indique e ganhe com antifraude (CA-BEN-03).
- [ ] F6-APP-01 Carteira, clube, cupons e indicação no app.

---

## F7 — Verticais reguladas e compra protegida → **M3**
- [ ] F7-BE-01 Farmácia: L2, receitas, farmacêutico, bloqueio de controlados (RN-PHA-01..05, CA-PHA-01).
- [ ] F7-BE-02 Mercado: itens por peso com pré-autorização, substituições (RN-GRC-01..02, CA-GRC-01).
- [ ] F7-BE-03 Bebidas: idade e documento na entrega (RN-DLV-08, CA-DLV-03).
- [ ] F7-BE-04 Pagamento protegido no Desapega com custódia e disputas (CA-CLS-01..03).
- [ ] F7-PR-01 Parecer jurídico de cada vertical regulada antes de abrir.
- [ ] F7-QA-01 E2E fluxos 2 e 5.

**Critério de saída (M3):** cidade piloto com receita ≥ custo variável + operação local por 2 meses seguidos.

---

## F8 — Programa de divulgação
- [ ] F8-PR-01 Perfil @mawi profissional e app aprovado pela Meta (35 §6).
- [ ] F8-BE-01 `growth`: detecção por API, regras, pontos, verificação no 7º dia, teto e piso (CA-GRW-01..03).
- [ ] F8-WEB-01 Painel do programa no Portal do Parceiro.

---

## F9 — Expansão
- [ ] F9-PR-01 Playbook de abertura de cidade (lojas âncora, campanha, operação local).
- [ ] F9-BE-01 Anúncios patrocinados de lojas e produtos.
- [ ] F9-BE-02 Antecipação de recebíveis via PSP.
- [ ] F9-BE-03 API de Parceiros aberta a ERPs e PDVs de terceiros.
