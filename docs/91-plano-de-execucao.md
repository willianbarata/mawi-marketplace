# 91 — Plano de execução passo a passo (para agentes de IA)

> Guia para quem vai **continuar a construção** do MAWI Marketplace (pessoa ou agente de IA, como o Antigravity).
> Ele não substitui os docs: diz **em que ordem** fazer, **qual spec escrever** e **quando parar para pedir decisão ao dono do produto**.
> Estado em 2026-12-15: F0 e F1 prontas (com pendências pontuais), F2 (Entrega) pronta com PSP simulado. Backend 182 testes, turbo 36/36, E2E 25 aprovados.

---

## 0. Prompt inicial (cole no agente)

```
Você vai continuar o projeto C:\dev\ecommerce\mawi-marketplace.
1. Leia, nesta ordem: CLAUDE.md, docs/README.md, docs/10-arquitetura.md, docs/11-convencoes.md,
   docs/60-testes-qualidade.md, docs/90-roadmap-checklists.md e este arquivo (docs/91-plano-de-execucao.md).
2. Use como modelo de código os módulos prontos (backend/src/Modules/Ordering, Delivery, Catalog)
   e como modelo de spec docs/specs/SPEC-DLV-001-entrega-propria.md.
3. Trabalhe UMA etapa por vez, na ordem da seção 4. Para cada etapa siga o ciclo da seção 2.
4. Nunca implemente uma spec que não esteja com Status: Aprovada. Escreva a spec como Proposta,
   pare e peça aprovação ao dono do produto.
5. Responda e escreva textos de tela em português do Brasil; código em inglês.
6. Não mexa em C:\dev\ecommerce\Ecommerce nem em C:\dev\ecommerce\Ecommerce-antigravity.
   Não apague os volumes docker orbe_*. Não faça commit/push sem o dono pedir.
```

---

## 1. Regras inegociáveis

Todas as do `CLAUDE.md`, mais o que a construção até aqui ensinou:

| Assunto | Regra |
|---|---|
| Spec | Só implementa com **Aprovada**. Divergiu? Atualize a spec (nova versão + linha no histórico) ou corrija o código. |
| Testes | Cada `CA-*` e cada `RN-*` relevante vira teste **com o ID no nome** (ex.: `CA_MKT_01_...`). |
| Módulos | Um módulo só referencia o projeto `*.Contracts` de outro. Teste de arquitetura quebra se não. |
| Dono do recurso | Toda entidade de vendedor implementa `IOwnedBySeller`; o handler chama `ISellerContextSetter.SetSeller`. **Todo endpoint `/seller/*` novo entra em `SellerIsolationTests`** (multipart já é tratado). |
| Padrões do backend | Minimal APIs, `IDispatcher` com `ICommand`/`IQuery`, `Result`/`Error` (nada de exceção para regra de negócio), jsonb via `JsonValue<T>.Map`. Erros com código `modulo.motivo`. |
| Licenças | Proibido: MediatR, AutoMapper, MassTransit v9+, FluentAssertions v8+, QuestPDF, ImageSharp. Antes de adicionar pacote, confira a licença (MIT/Apache/BSD). |
| Arquivos | Use `IFileStorage` (S3/SeaweedFS; memória nos testes) e `IImageProcessor` (SkiaSharp). Público só sob a chave `public/...`; privado só por rota autorizada. |
| Regulatório | Regras do `docs/03` (CDC, LGPD, farmácia, gás, bebidas, proibidos) são critérios de aceite. |
| Frontend | Textos só via `packages/i18n` (pt-BR). Cores só por tokens (hex é erro de lint). Telas com os estados de `docs/50 §6` (carregando, vazio, erro, sem conexão). |
| Gestão | Nada de referência ao MAWI Gestão. Integração só pela API de Parceiros e webhooks (`docs/12`). |

### Comandos e pegadinhas

| Para | Comando |
|---|---|
| Subir infraestrutura e dados demo | `docker compose -f infra/docker-compose.yml up -d --wait` e depois `dotnet run --project backend/src/Host/Mawi.Market.Api -- seed-demo` |
| Testes do backend | `cd backend && dotnet test` |
| Migração | `dotnet ef migrations add Nome --project <Infra do módulo> --context <Contexto> --output-dir Persistence/Migrations --no-build` (compile antes) |
| Compilar com a API rodando | Pare antes: `Get-Process Mawi.Market.Api \| Stop-Process -Force` (DLL travada) |
| Regenerar o `api-client` | API rodando em `localhost:5180`, depois `cd packages/api-client && rm -rf src/generated && pnpm openapi && pnpm generate` |
| Lint, tipos e testes do front | `npx -y pnpm@10.10.0 turbo run lint typecheck test` |
| E2E | `cd e2e && npx playwright test` (sobe API, Portal, Backoffice e apps web) |
| Carga | `node e2e/load/friday-night.mjs` (ver README) |
| `pnpm install` com EPERM | Pare os servidores Expo/Next abertos antes. |

Nos testes de integração (`ApiFactory`): storage em memória e cache público desligado. Contas de demonstração e códigos OTP de desenvolvimento estão no README.

---

## 2. Ciclo de cada etapa

1. **Ler a base**: o(s) doc(s) de domínio indicados na etapa (regras `RN-*` e critérios `CA-*` já estão lá).
2. **Escrever a spec** em `docs/specs/SPEC-XXX-NNN-titulo.md` usando `docs/templates/spec-funcionalidade.md`, com **Status: Proposta**. Toda regra e critério com ID. Seção 8 (Tarefas) em passos pequenos. Adicionar a linha em `docs/specs/README.md`.
3. **Parar e pedir aprovação** ao dono do produto. Liste as decisões em aberto no fim da spec.
4. **Implementar** na ordem: domínio → aplicação → infraestrutura + migração → API → testes de integração (CA/RN + isolamento) → `api-client` → telas → E2E.
5. **Verificar**: `dotnet test`, `turbo run lint typecheck test`, E2E do fluxo, e abrir a tela no navegador.
6. **Fechar**: spec vira `Aprovada · implementada (vX.Y)` com histórico; marcar `[x]` no `90-roadmap-checklists.md` (ou anotar o que falta em itálico); atualizar o README se mudar como rodar.

**Pare e pergunte** sempre que: a etapa depender de ADR não aceito; uma regra do `docs/03` tiver ⚖️ sem parecer; for preciso conta/credencial externa (PSP, SMS, Apple, Google, Meta); ou a implementação precisar contrariar um doc.

---

## 3. Decisões do dono que destravam etapas

| Decisão | Destrava | Onde |
|---|---|---|
| Aprovar SPEC-RT-001 e SPEC-REV-001 | Etapas 1 e 2 | `docs/specs/` |
| ADR-005 — PSP do marketplace | PSP real, nível L1, sandbox noturno, F3 (estorno parcial real), F5 (saque), F6 (clube), F7 (custódia) | `docs/adr/ADR-005` |
| ADR-004 — Mapas | Cotação por rota, mapa definitivo (o atual usa tiles OSM só para desenvolvimento) | `docs/adr/ADR-004` |
| ADR-003 — Motor de busca | Busca de Lojas (F3) e do Desapega (F4) | `docs/adr/ADR-003` |
| ADR-001 e ADR-002 (estão "Proposta") | Formalizar o que já foi construído | `docs/adr/` |
| Provedores de SMS/WhatsApp, contas Apple/Google | Login real, push | etapa 7 |
| Pareceres jurídicos (⚖️ do `docs/03`) | F7 inteira, NFS-e, termos | F0-PR-04, F7-PR-01 |

Tarefas só do dono (o agente **não** faz): F0-PR-01..06, F2-PR-01, F5-PR-01, F7-PR-01, F8-PR-01, F9-PR-01, e F0-OP-01/04 (repositório remoto, staging — exigem contas).

---

## 4. Etapas, em ordem

Legenda: **Spec** a escrever · **Base** docs com as regras · **Depende** do que precisa antes · **Pronto quando** critério de saída.

### Bloco A — Fechar a F2 (Entrega)

**Etapa 1 — Tempo real e push** · F2-BE-05
- Spec: **SPEC-RT-001** (já escrita, aguarda aprovação).
- Tarefas: hub SignalR autenticado (grupos por pedido e por loja, só membros/dono do pedido); eventos de status do pedido, novo pedido na loja e posição do entregador; Redis backplane; push via Expo Notifications com registro do token por aparelho; trocar o polling do app MAWI, MAWI Parceiro, Portal e MAWI Entregador por assinatura (com polling de reserva quando a conexão cair).
- Pronto quando: CAs da spec passam; isolamento (loja A não recebe evento da loja B); E2E fluxo 3 sem esperar o polling.

**Etapa 2 — Avaliações** · F2-BE-06, fecha F2-APP-01
- Spec: **SPEC-REV-001** (já escrita). Base: `docs/20 §20.5` (RN-REV-01..02).
- Tarefas: módulo `reviews`; avaliação após entrega; nota média na vitrine; resposta da loja no Portal; moderação mínima no Backoffice; tela de avaliar no app MAWI.
- Pronto quando: CAs passam; E2E fluxo 3 termina com a avaliação.

**Etapa 3 — Financeiro da loja** · F2-BE-07
- Spec: **SPEC-FIN-001 — Extrato, repasses e relatório mensal**. Base: `docs/20 §20.9` (RN-FIN-01), `docs/02` (comissão), `docs/03 §4` (tributos ⚖️).
- Tarefas: módulo `finance` lendo eventos de pagamento/pedido; extrato por pedido (bruto, comissão, taxa, líquido); débitos de pagamento na entrega (loja recebeu em dinheiro e deve a comissão); relatório mensal em CSV; tela "Financeiro" no Portal. NFS-e da comissão fica como **interface** (`IInvoiceIssuer`) com implementação simulada até haver provedor.
- Pronto quando: soma do extrato bate com os pagamentos do mês em teste; isolamento.

**Etapa 4 — Suporte e reembolso manual** · F2-BE-08
- Spec: **SPEC-SUP-001 — Chamados por pedido e reembolso auditado**. Base: `docs/20 §20.7` (RN-SUP-01..02), SPEC-AUD-001.
- Tarefas: módulo `support`; cliente abre chamado a partir do pedido; fila no Backoffice com SLA; reembolso total/parcial manual pelo `payments` (estorno já existe) com motivo obrigatório e trilha de auditoria; loja vê chamados dos seus pedidos.
- Pronto quando: reembolso parcial sai do pagamento certo e aparece no extrato (etapa 3).

**Etapa 5 — Site indexável e pedido pela web** · F2-WEB-01
- Spec: **SPEC-WEB-001 — Páginas de loja e cardápio com SEO; pedido no site**. Base: `docs/50 §4`.
- Tarefas: `apps/web` com metadata, Open Graph, dados estruturados (`Restaurant`, `Menu`), `sitemap.xml` por cidade, `robots.txt`; login por telefone no site; sacola e checkout reaproveitando a API de pedido (hoje o site diz "use o app").
- Pronto quando: Lighthouse SEO ≥ 90 na página da loja; E2E de pedido no site (desktop e mobile).

**Etapa 6 — Logo e capa da loja** · pendência do F1-BE-02
- Spec: **SPEC-SEL-003 — Identidade visual da loja**. Base: `docs/31 §1`, `docs/32 §2`.
- Tarefas: upload de logo e capa no Portal (reaproveitar `IFileStorage` + miniatura); mostrar no app, site e Backoffice.
- Pronto quando: imagem inválida é recusada; isolamento; vitrine mostra logo/capa.

**Etapa 7 — Login real** · fecha F1-BE-01 (**precisa de contas externas**)
- Spec: **SPEC-IDN-002 — Provedor de SMS/WhatsApp e login com Google/Apple**. Base: `docs/20 §20.1`, SPEC-IDN-001.
- Tarefas: implementação real de `IOtpSender` (Identity/Application/Ports.cs) (provedor escolhido pelo dono) mantendo o simulado em dev; Google e Apple Sign-In nos apps e no site; vínculo de conta pelo telefone.
- Pronto quando: login real funciona em build de teste; o modo dev continua mostrando o código.

**Etapa 8 — PSP real** · fecha F2-BE-02, F1-BE-02 (L1) e F2-QA-01 (**depende do ADR-005**)
- Spec: **SPEC-PAY-002 — Adaptador do PSP escolhido**. Base: ADR-005, SPEC-PAY-001, `docs/20 §20.4`.
- Tarefas: implementar `IPaymentGateway` (Payments/Application), a mesma interface do simulado: (Pix, cartão tokenizado, split, estorno parcial, webhooks com assinatura e idempotência); subconta da loja = nível L1; job noturno de E2E contra o sandbox.
- Pronto quando: CA-PAY-01..02 passam contra o sandbox; o simulado continua para dev/testes.

**Etapa 9 — Cotação de frete por rota** · fecha F2-BE-04 (**depende do ADR-004**)
- Spec: **SPEC-DLV-002 — Cotação por rota e mapa de produção**. Base: `docs/33 §2`, ADR-004.
- Tarefas: `IRouteProvider` (provedor do ADR); cache de rotas; faixa por raio continua como reserva; trocar tiles OSM de dev pelo provedor no app e no MAWI Entregador.
- Pronto quando: cotação usa distância de rota; queda do provedor cai na faixa de raio sem erro ao cliente.

**Etapa 10 — Operação do repositório** · F0-OP-02, F0-QA-01
- Sem spec (infra). Rodar o `.github/workflows/ci.yml` quando houver repositório remoto (F0-OP-01, dono); incluir Maestro no CI.

---

### Bloco B — F3 Lojas (marketplace) + conector

**Etapa 11 — Catálogo de varejo**
- Spec: **SPEC-CAT-002 — Produto com variações, estoque e importação por planilha**. Base: `docs/31 §2` (RN-MKT-01..03), SPEC-CAT-001.
- Tarefas: produto (não cardápio) com SKU, variações (tamanho/cor), estoque por variação com reserva no checkout; importação CSV/XLSX no Portal com relatório de erros por linha (biblioteca de licença livre).
- Pronto quando: estoque não fica negativo com pedidos simultâneos (teste de concorrência, como o do número de pedido).

**Etapa 12 — Carrinho com várias lojas e recusa parcial** · F3-BE-01
- Spec: **SPEC-MKT-001**. Base: `docs/31 §3–4` (RN-MKT-04 e 06, CA-MKT-01..02).
- Tarefas: carrinho agrupado por loja → um "pedido-pai" com subpedidos por loja; pagamento único com split por loja; recusa de uma loja estorna só a parte dela; frete por loja.
- Pronto quando: CA-MKT-01..02 passam; E2E fluxo 6.

**Etapa 13 — Prazo de aceite, devolução e arrependimento** · F3-BE-02
- Spec: **SPEC-MKT-002**. Base: `docs/31 §3–5` (RN-MKT-05 e 07, CA-MKT-03..04), `docs/03 §1` (CDC, 7 dias).
- Tarefas: prazo de aceite com cancelamento automático; solicitação de devolução com motivo e fotos; arrependimento em 7 dias com reembolso; logística reversa simples (loja combina coleta).
- Pronto quando: CA-MKT-03..04 passam; E2E fluxo 7.

**Etapa 14 — Busca** · F3-BE-03 (**depende do ADR-003**)
- Spec: **SPEC-SRC-001 — Índice de produtos e lojas**. Base: ADR-003, `docs/31 §2`, `docs/20 §20.3` (distância).
- Tarefas: módulo `search` alimentado por eventos do catálogo/lojas (Outbox); facetas (categoria, preço, entrega hoje), filtro por distância/área de entrega; reindexação completa por comando.
- Pronto quando: meta de carga de busca (p95 < 300 ms com 500 usuários) no script de carga.

**Etapa 15 — API de Parceiros** · F3-BE-04
- Spec: **SPEC-PRT-001 — Aplicações, OAuth por loja, escopos e webhooks assinados**. Base: `docs/12 §2` (RN-INT-01..03).
- Tarefas: módulo `partners`; cadastro de aplicação no Backoffice; OAuth (authorization code + PKCE) com consentimento da loja; escopos (`catalog:write`, `orders:read`, ...); webhooks HMAC com reenvio e painel de entregas; catálogo somente leitura quando integrado (RN-INT-01); pedido volta ao Parceiro se integrador não aceitar (RN-INT-02).
- Pronto quando: um cliente de teste (em `e2e/`) vincula, envia catálogo e recebe `order.created`.

**Etapa 16 — Conector MAWI Gestão** · F3-BE-05
- **Não é deste repositório.** Fica no repositório do MAWI Gestão, que este agente não deve tocar. Entregar só a spec **SPEC-INT-001** descrevendo o contrato (`docs/12 §3`) e parar para o dono decidir quem implementa lá.

**Etapa 17 — Telas de Lojas** · F3-APP-01, F3-WEB-01, F3-QA-01
- Sem spec nova (usam as das etapas 11–15; cada uma inclui sua seção 6.6 Frontend).
- Tarefas: aba Lojas no app (busca, produto, carrinho agrupado por loja, devolução); site com página de produto e loja (SEO, `Product`); Portal: importação e tela de integrações.
- Pronto quando: E2E fluxos 6, 7 e 9 (o 9 precisa do staging dos dois produtos — dono).

---

### Bloco C — F4 Desapega (M2)

**Etapa 18 — Anúncios** · F4-BE-01
- Spec: **SPEC-CLS-001 — Ciclo do anúncio**. Base: `docs/30 §1–2` (RN-CLS-01..07), níveis V0/V1 do `docs/20 §20.2`.
- Tarefas: módulo `listings`; rascunho → publicado → pausado/vendido/expirado; validade e renovação; limites por nível; detecção de duplicatas (hash de foto + texto); até N fotos (reaproveitar storage); atributos por categoria (taxonomia já tem).
- Pronto quando: RN-CLS-01..07 com teste; isolamento por anunciante.

**Etapa 19 — Moderação e confiança** · F4-BE-03
- Spec: **SPEC-TNS-001 — Moderação, denúncias, proibidos e bloqueios**. Base: `docs/20 §20.6` (RN-TNS-01..07, CA-TNS-01..02), `docs/03 §5.6`.
- Tarefas: módulo `trust`; regras automáticas (lista de proibidos da taxonomia, palavras, preço absurdo) antes de publicar; fila humana; denúncias que despublicam ao atingir limite; recurso; bloqueio de conta.
- Pronto quando: CA-TNS-01..02; E2E fluxo 10.

**Etapa 20 — Chat** · F4-BE-02
- Spec: **SPEC-CHT-001 — Conversas, propostas e alertas de segurança**. Base: `docs/30 §4` (RN-CLS-08 em diante), RN-TNS-04. Depende da etapa 1 (SignalR).
- Tarefas: módulo `chat`; conversa por anúncio; proposta de preço; alerta quando aparecer telefone, link ou pedido de pagamento fora; denúncia de mensagem; retenção conforme LGPD.
- Pronto quando: só os dois participantes leem a conversa (teste de isolamento); alertas disparam.

**Etapa 21 — Busca do Desapega** · F4-BE-04 (**depende do ADR-003**)
- Spec: **SPEC-CLS-002 — Busca, alertas e favoritos**. Base: `docs/30 §3`.
- Tarefas: indexar anúncios no `search` da etapa 14; filtros por atributos e distância; alerta de busca salva (push); favoritos.

**Etapa 22 — Destaques e plano profissional** · F4-BE-05 (precisa do PSP real)
- Spec: **SPEC-ADS-001**. Base: `docs/30 §6`, `docs/02` (R6, R7).

**Etapa 23 — Telas do Desapega** · F4-APP-01, F4-WEB-01, F4-WEB-02, F4-QA-01
- App: anunciar com câmera, sugestão de categoria e preço, meus anúncios, chat. Site: anúncio e categoria+cidade com SEO e sitemap. Backoffice: filas de moderação e denúncias com SLA.
- Pronto quando: E2E fluxos 1 e 10; carga da busca.

---

### Bloco D — F5 Rede MAWI de entregadores

**Etapa 24 — Cadastro do entregador** · F5-BE-01
- Spec: **SPEC-LOG-001**. Base: `docs/33 §4` (RN-LOG-07). Documentos com validade (reaproveitar o fluxo de licenças da loja).

**Etapa 25 — Despacho** · F5-BE-02, F5-QA-01
- Spec: **SPEC-LOG-002 — Ofertas sequenciais e regras públicas**. Base: `docs/33 §1–3` (RN-LOG-01..05, CA-LOG-01..03). Depende da etapa 1.
- Pronto quando: CA-LOG-01..03; E2E fluxo 8; carga do rastreio (300 entregadores a cada 5 s, `docs/60 §3`).

**Etapa 26 — Ganhos e saque** · F5-BE-03 (precisa do PSP real)
- Spec: **SPEC-LOG-003**. Base: RN-LOG-06, `docs/20 §20.4` (carteira).

**Etapa 27 — App do entregador completo** · F5-APP-01
- Ofertas, GPS em segundo plano, ganhos. Seguro e termos (F5-PR-01) são do dono e precisam estar prontos antes de abrir.

---

### Bloco E — F6 Benefícios

| Etapa | Item | Spec | Base |
|---|---|---|---|
| 28 | F6-BE-01 Cupons | SPEC-BEN-001 | `docs/34` (CA-BEN-01, RN-BEN-*) |
| 29 | F6-BE-02 Carteira e cashback | SPEC-WAL-001 | `docs/20 §20.4` (RN-WAL-01..02, CA-WAL-01), RN-BEN-01 |
| 30 | F6-BE-03 Clube MAWI+ (PSP real) | SPEC-BEN-002 | `docs/34` (CA-BEN-02) |
| 31 | F6-BE-04 Indique e ganhe | SPEC-BEN-003 | `docs/34` (CA-BEN-03) |
| 32 | F6-APP-01 Telas no app | (nas specs acima) | `docs/50` |

Atenção à **ordem de aplicação** de cupom, cashback e frete grátis (definir na SPEC-BEN-001 e reutilizar nas outras).

---

### Bloco F — F7 Verticais reguladas (M3) — **só depois do parecer jurídico (F7-PR-01)**

| Etapa | Item | Spec | Base |
|---|---|---|---|
| 33 | F7-BE-01 Farmácia | SPEC-PHA-001 | `docs/32` (RN-PHA-01..05, CA-PHA-01), `docs/03 §5.1` |
| 34 | F7-BE-02 Mercado (peso e substituição) | SPEC-GRC-001 | `docs/32` (RN-GRC-01..02, CA-GRC-01) |
| 35 | F7-BE-03 Bebidas (idade na entrega) | SPEC-DLV-003 | RN-DLV-08, CA-DLV-03, `docs/03 §5.3` |
| 36 | F7-BE-04 Compra protegida no Desapega | SPEC-CLS-003 | `docs/30 §5` (CA-CLS-01..03), ADR-005 |
| 37 | F7-QA-01 | — | E2E fluxos 2 e 5 |

---

### Bloco G — F8 Programa de divulgação e F9 Expansão

| Etapa | Item | Spec | Observação |
|---|---|---|---|
| 38 | F8-BE-01 `growth` | SPEC-GRW-001 | `docs/35` (RN-GRW-01..06, CA-GRW-01..03). Precisa do app aprovado pela Meta (F8-PR-01). |
| 39 | F8-WEB-01 Painel no Portal | (na SPEC-GRW-001) | |
| 40 | F9-BE-01 Anúncios patrocinados | SPEC-ADS-002 | Reusa SPEC-ADS-001 e a busca. |
| 41 | F9-BE-02 Antecipação de recebíveis | SPEC-PAY-003 | Depende do PSP. |
| 42 | F9-BE-03 API aberta a ERPs/PDVs | SPEC-PRT-002 | Estende a SPEC-PRT-001 (limites, portal do desenvolvedor). |

---

## 5. Paralelismo

Se houver mais de um agente, **um por módulo** e nunca dois no mesmo arquivo. Combinações seguras depois da etapa 1:
- etapas 3 (finance) e 6 (logo/capa);
- etapas 11 (catálogo de varejo) e 18 (anúncios), se o dono aprovar começar a F4 em paralelo (o ADR-006 diz Entrega → Lojas → Desapega);
- telas (`apps/*`) de uma etapa enquanto o backend da seguinte é feito, desde que o `api-client` só seja regenerado por um agente.

Arquivos compartilhados que geram conflito: `packages/i18n/src/pt-BR.ts`, `packages/api-client/src/generated`, `WebComposition.cs`, `Directory.Packages.props`, `docs/90-roadmap-checklists.md`, `docs/specs/README.md`.
