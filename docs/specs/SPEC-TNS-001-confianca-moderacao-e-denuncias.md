# SPEC-TNS-001 — Módulo `trust`: moderação automática, fila humana, denúncias, proibidos e bloqueios

Status: **Aprovada · implementada (v1.0)** (dono do produto, 2026-12-16)
Módulo: `trust` (integrado com `listings`, `identity`, `audit`, `backoffice` e `web`) · Fase: F4 — Desapega (Bloco C — Etapa 19, `F4-BE-03` + `F4-WEB-02`) · Autor: Antigravity · Data: 2026-12-16
Specs relacionadas: [docs/20-nucleo.md](../20-nucleo.md) (§20.6 `RN-TNS-01..07`, `CA-TNS-01..02`), [docs/03-regulatorio.md](../03-regulatorio.md) (§5.6), [docs/30-classificados.md](../30-classificados.md) (§2), [docs/60-testes-qualidade.md](../60-testes-qualidade.md) (Fluxo 10), [SPEC-CLS-001](SPEC-CLS-001-ciclo-do-anuncio.md), [SPEC-IDN-001](SPEC-IDN-001-login-e-conta.md), [SPEC-AUD-001](SPEC-AUD-001-auditoria-e-registros-de-acesso.md)

## 1. Contexto e problema
Com o ciclo do anúncio do Desapega em funcionamento (`SPEC-CLS-001`), o próximo passo do **Bloco C (F4 — Desapega)** é proteger compradores, anunciantes e a plataforma contra itens proibidos, golpes de preço absurdamente baixo, anúncios denunciados e reincidentes banidos — mantendo o menor atrito possível para quem é honesto.

O módulo `listings` já expõe a porta `IListingModerationGate` (atualmente com implementação padrão permissiva). Nesta etapa, criamos o módulo **`trust`**, que assume essa porta com motor de regras automáticas, fila humana com SLA, sistema de denúncias, lista versionada de itens proibidos, detecção de golpes em texto (pronta para o `chat` na Etapa 20), sanções graduais com recurso e bloqueio de re-cadastro por telefone, CPF ou dispositivo.

Atores envolvidos (`docs/01`):
- **A01 / A02 (Consumidor / Anunciante PF)**: denuncia anúncios suspeitos; vê o motivo claro quando um anúncio é recusado ou enviado para revisão; pode abrir **recurso** contra recusa ou despublicação.
- **A07 (Operação / Moderador MAWI)**: opera as filas de moderação e denúncias com SLA no Backoffice, mantém a lista versionada de termos proibidos e aplica sanções graduais (aviso, limite, suspensão, banimento).

## 2. Histórias de usuário
- **US-TNS-01 (Bloqueio automático de proibidos)**: como **plataforma**, quero barrar automaticamente anúncios com termos ou categorias proibidas (`docs/03 §5.6`) antes que fiquem públicos e mostrar o motivo ao anunciante (`RN-TNS-01`).
- **US-TNS-02 (Lista versionada de proibidos)**: como **operador MAWI**, quero cadastrar, editar e desativar termos proibidos e regras de revisão no Backoffice com histórico completo de versões (`RN-TNS-02`).
- **US-TNS-03 (Preço suspeito → fila humana)**: como **plataforma**, quero segurar em fila humana (`UnderReview`) anúncios cujo preço esteja muito abaixo da mediana da categoria (ex.: ≥ 75% abaixo, como "iPhone 15 lacrado R$ 300"), evitando golpes visíveis na vitrine (`CA-TNS-01`).
- **US-TNS-04 (Denúncias com despublicação automática)**: como **consumidor**, quero denunciar um anúncio; ao atingir 3 denúncias de usuários distintos, o anúncio deve sair da vitrine automaticamente até revisão humana (`RN-TNS-03`).
- **US-TNS-05 (Análise de risco em mensagens)**: como **plataforma**, quero detectar pedidos de pagamento fora do app, telefones, links externos e padrões de golpe sem bloquear o envio, devolvendo alertas de segurança e registrando o sinal de risco (`RN-TNS-04`, `CA-TNS-02`).
- **US-TNS-06 (Sanções graduais, recurso e anti-evasão)**: como **operador MAWI**, quero aplicar aviso, limite, suspensão ou banimento com trilha auditável (`RN-TNS-05`), permitir recurso ao anunciante e impedir que um usuário banido crie nova conta com o mesmo telefone, CPF ou `deviceId` (`RN-TNS-06`).
- **US-TNS-07 (Habitualidade PF → profissional)**: como **plataforma**, quero monitorar o volume mensal de vendas PF (`RN-TNS-07`): acima de `N` vendas em 30 dias avisar o anunciante; acima de `2N` exigir plano profissional.

## 3. Regras de negócio
- **RN-TNS-01 (Anúncio proibido nunca publica)**: na avaliação de `IListingModerationGate`, o texto normalizado (`título + descrição`) é confrontado contra os termos ativos da lista versionada (`ProhibitedTerm`):
  - Termo com severidade `Block` → retorna `Rejected` com o motivo amigável configurado; o anúncio nunca vai para a vitrine e o anunciante vê o motivo em `/meus-anuncios`.
  - Termo com severidade `Review` → retorna `PendingReview`, mantém o anúncio em `UnderReview` e abre um `ModerationCase` na fila humana com SLA.
- **RN-TNS-02 (Lista de proibidos versionada)**: tabela `trust.prohibited_terms` + histórico imutável `trust.prohibited_term_history` (quem, quando, versão, ação `created | updated | deactivated`, antes/depois). Semeada na migração com o conjunto base de `docs/03 §5.6` (armas, munições, drogas, medicamentos, animais silvestres, documentos pessoais, falsificados/réplica, fogos de artifício, botijão/GLP, esquema/pirâmide financeira).
- **RN-TNS-03 (Denúncias e despublicação com 3 usuários distintos)**:
  - Qualquer conta autenticada pode denunciar (`listing`, `seller`, `account`, `message`, `review`) informando motivo (`prohibited_item`, `scam`, `counterfeit`, `wrong_category`, `offensive`, `duplicate`, `other`) e descrição opcional.
  - Uma mesma conta não pode inflar contagem denunciando o mesmo alvo várias vezes (`409 trust.already_reported`).
  - Ao atingir **3 denúncias de contas distintas** sobre o mesmo anúncio publicado (parâmetro `AutoUnpublishReportThreshold = 3`), o `trust` despublica o anúncio automaticamente (`UnderReview`) via contrato `IListingModerationCallback` e abre/eleva o `ModerationCase` na fila humana com prioridade alta.
- **RN-TNS-04 (Detecção de risco em texto sem bloqueio — `CA-TNS-02`)**:
  - Serviço `ITextSafetyAnalyzer` (exposto em `Trust.Contracts` para o `chat` da Etapa 20 e via endpoint `POST /api/v1/trust/analyze-text`) detecta:
    - pedido de pagamento fora do app (ex.: `"paga por fora"`, `"pix por fora"`, `"deposita antes"`, `"transferência direta"`),
    - padrões de golpe conhecidos (`"comprovante falso"`, `"intermediário"`, `"primo vai buscar"`, `"código do whatsapp"`),
    - telefone/WhatsApp e links externos (`http://`, `https://`, `wa.me`, `bit.ly`, etc.).
  - **Nunca bloqueia** o texto (`Allowed = true`), mas retorna lista de `SafetyAlert` (`Code`, `Severity`, `Message`) e grava `RiskSignal` no histórico da conta remetente.
- **RN-TNS-05 (Decisão auditável e SLA)**: toda decisão automática ou humana grava um registro imutável em `trust.moderation_decisions` contendo: `ActorAccountId` (null = automático), `DecidedAt`, `Action`, `RuleCode`, `Reason`, `EvidenceJson` — além de registrar em `IAuditTrail`. Cada caso na fila humana possui `SlaDueAt` (padrão: 4 h para denúncias/alta prioridade, 12 h para revisão de preço/conteúdo).
- **RN-TNS-06 (Sanções graduais, banimento e bloqueio de re-cadastro)**:
  - Sanções por conta: `Warning` (aviso), `ListingLimit` (reduz teto ativo para 1), `Suspension` (suspensão temporária até `ExpiresAt` — bloqueia novas publicações e acesso), `Ban` (banimento definitivo).
  - Ao aplicar `Ban`, o `trust` grava hashes SHA-256 normalizados (`trust.ban_identifiers`) do **telefone**, **CPF** (se houver) e **`deviceId`** recentes da conta, e aciona o bloqueio/revogação de sessões em `identity` via contrato `IAccountEnforcement`.
  - O módulo `identity` consulta `IBanRegistry` (porta em `Identity.Contracts`, implementada pelo `trust`) no envio/verificação de OTP e no cadastro de CPF: se telefone, CPF ou `deviceId` constar na lista de banidos, recusa com `403 identity.account_banned`.
- **RN-TNS-07 (Habitualidade PF → profissional)**:
  - Consulta vendas concluídas (`Status == Sold`) nos últimos 30 dias via `IListingSalesMetrics` (em `Listings.Contracts`).
  - Limite configurável (`PfMonthlySalesSoftLimit = 5`, hard limit `= 2 * N = 10`, com override opcional por cidade em `TrustOptions`).
  - Entre `N` e `2N - 1` vendas: registra `RiskSignal` e sinaliza convite para plano profissional (`ProfessionalHint = true`) sem impedir a publicação.
  - Em `>= 2N` vendas: bloqueia nova publicação PF com `409 trust.professional_required` (ou envia orientação clara).
- **Preço muito abaixo da mediana (`CA-TNS-01`)**:
  - Ao avaliar um anúncio com `PriceCents > 0`, o `trust` consulta os preços publicados na mesma categoria (`IListingModerationCallback.GetCategoryPricesAsync`) ou um piso de referência configurável por categoria (usado quando há poucos anúncios na categoria, garantindo proteção já no dia 1 — ex.: `Celulares e eletrônicos` com referência mínima de R$ 1.500 quando o título mencionar marcas/modelos premium ou quando a mediana da categoria estiver disponível).
  - Quando `PriceCents <= median * 0.25` (≥ 75% abaixo da mediana com amostra ≥ 3 anúncios na categoria) **ou** preço abaixo do piso de referência para palavras-chave de alto valor (ex.: `"iphone"`, `"macbook"`, `"playstation 5"`), retorna `PendingReview` (`rule = "price_anomaly"`) e cria `ModerationCase` na fila humana.
- **Recurso (`Appeal`)**:
  - Anunciante com anúncio `Rejected` ou `UnderReview` (por denúncias) pode abrir 1 recurso por decisão (`POST /api/v1/me/trust/appeals`) informando justificativa.
  - Operador analisa o recurso no Backoffice:
    - **Aprovar recurso**: reativa/publica o anúncio via `IListingModerationCallback.ApproveFromModerationAsync` e registra `ModerationDecision`.
    - **Manter recusa**: mantém o anúncio recusado/removido e registra o motivo final.

## 4. Critérios de aceite (viram testes)
- **CA-TNS-01 (Preço absurdo → fila humana)**: **Dado** uma categoria com mediana de preços (ex.: celulares ~R$ 2.000) e um anúncio com título `"iPhone 15 lacrado"` a **R$ 300** (≥ 75% abaixo da mediana), **quando** o anunciante publica, **então** o anúncio fica em `under_review` (não aparece na vitrine pública `/api/v1/public/listings`) e um `ModerationCase` aparece na fila humana do Backoffice com `rule = "price_anomaly"` e SLA definido.
- **CA-TNS-02 (Detecção de golpe em mensagem sem bloquear)**: **Dado** uma mensagem contendo `"me paga por fora no Pix"`, **quando** analisada pelo `trust` (`ITextSafetyAnalyzer` / endpoint), **então** o envio não é bloqueado (`allowed = true`), um alerta de segurança (`off_platform_payment`) é retornado e um `RiskSignal` fica registrado no histórico da conta.
- **CA-TNS-03 (Termo proibido bloqueia publicação e lista é versionada — `RN-TNS-01/02`)**: **Dado** um termo proibido ativo (ex.: `"revólver"` ou termo recém-cadastrado pelo Backoffice), **quando** um anunciante tenta publicar anúncio contendo o termo no título ou descrição, **então** o anúncio vira `rejected` com o motivo visível ao anunciante e não aparece na vitrine; edições na lista incrementam a versão e gravam histórico imutável.
- **CA-TNS-04 (3 denúncias distintas despublicam e recurso republica — `RN-TNS-03/05`)**: **Dado** um anúncio publicado, **quando** 3 usuários distintos o denunciam (e uma 2ª denúncia do mesmo usuário é recusada com `409`), **então** o anúncio sai da vitrine pública (`under_review`) e entra na fila humana; **quando** o anunciante abre recurso e o operador aprova, **então** o anúncio volta a ficar publicado e todas as decisões ficam gravadas com ator, data, regra e evidência.
- **CA-TNS-05 (Banimento bloqueia re-cadastro por telefone, CPF e dispositivo — `RN-TNS-06`)**: **Dado** uma conta banida pelo Backoffice, **quando** alguém tenta iniciar login OTP com o mesmo telefone, ou com outro telefone usando o mesmo `deviceId`, ou cadastrar o mesmo CPF em outra conta, **então** todas as tentativas são recusadas com `403 identity.account_banned`.
- **CA-TNS-06 (Habitualidade PF `N` / `2N` — `RN-TNS-07`)**: **Dado** um anunciante PF com `N` vendas nos últimos 30 dias, **quando** publica novo anúncio, **então** recebe aviso/sinal para plano profissional; ao atingir `2N` vendas no período, nova publicação PF é bloqueada (`409 trust.professional_required`).
- **CA-TNS-07 (Isolamento e permissões)**: usuário comum não acessa fila de moderação/lista de proibidos/sanções (`403`) nem vê recursos de terceiros (`404`).

## 5. Fora de escopo desta etapa
- Classificador visual de imagens via ML/serviço externo (entra depois como extensão de `IListingModerationGate`; nesta etapa a moderação automática cobre categoria proibida, texto/termos versionados, anomalia de preço e duplicatas/hashes).
- Interface de chat em tempo real (Etapa 20 — `SPEC-CHT-001`, que consumirá diretamente o `ITextSafetyAnalyzer` já entregue aqui).
- Cobrança real de plano profissional via PSP (Etapa 22 — `SPEC-ADS-001`).

## 6. Desenho técnico

### 6.1 Módulos e contratos (limites arquiteturais)
- Novo módulo **`Trust`** (`Mawi.Market.Modules.Trust.{Contracts,Domain,Application,Infrastructure}`):
  - `Trust.Contracts`: `TrustModuleInfo` (`Code = "trust"`, `Schema = "trust"`), `TrustPermissions` (`trust.moderate`, `trust.manage`), `ITextSafetyAnalyzer`, `TextSafetyResult`, `SafetyAlert`, eventos de integração (`ModerationCaseOpenedIntegrationEvent`, `AccountSanctionedIntegrationEvent`).
  - Substitui `DefaultListingModerationGate` no DI (`ListingsModule` registra `TryAddScoped<IListingModerationGate, DefaultListingModerationGate>()` e `TrustModule` registra `AddScoped<IListingModerationGate, TrustListingModerationGate>()`).
- Extensões mínimas de contratos existentes (sem dependência circular):
  - `Listings.Contracts`: `IListingModerationCallback` (`GetCategoryPricesAsync`, `CountOwnerSalesSinceAsync`, `ApplyModerationActionAsync(listingId, action, reason)` — permite ao `Trust` despublicar por denúncias, aprovar ou recusar da fila humana/recurso).
  - `Identity.Contracts`: `IBanRegistry` (`IsPhoneBannedAsync`, `IsCpfBannedAsync`, `IsDeviceBannedAsync` — implementação padrão permissiva em `Identity`, substituída por `TrustBanRegistry` no `Trust`) + `IAccountEnforcement` (`GetEnforcementSnapshotAsync(accountId)` retornando telefone/CPF/deviceIds recentes para gerar hashes de banimento, e `ApplyBanBlockAsync(accountId, reason)` para bloquear/revogar sessões).

### 6.2 Endpoints
- **Usuário autenticado (`/api/v1/trust/*` e `/api/v1/me/trust/*`)**:
  - `POST /api/v1/trust/reports` — registra denúncia (`targetType`, `targetId`, `reason`, `details`).
  - `POST /api/v1/trust/analyze-text` — analisa mensagem de texto e devolve alertas não-bloqueantes (`CA-TNS-02`).
  - `GET /api/v1/me/trust/appeals` — lista recursos abertos pela própria conta.
  - `POST /api/v1/me/trust/appeals` — abre recurso contra recusa/despublicação de anúncio ou sanção (`listingId` ou `sanctionId`, `justification`).
  - `GET /api/v1/me/trust/status` — mostra avisos/sanções ativas e contagem de vendas PF 30 dias (`RN-TNS-07`).
- **Backoffice (`/api/v1/admin/trust/*` — `.RequirePermission(TrustPermissions.Moderate)` / `TrustPermissions.Manage`)**:
  - `GET /api/v1/admin/trust/cases?status=open` — fila humana de moderação e denúncias ordenada por SLA (`SlaDueAt`).
  - `POST /api/v1/admin/trust/cases/{id}/decide` — decisão do operador (`approve`, `reject`, `remove`, `ban_owner`) com motivo obrigatório (`RN-TNS-05`).
  - `GET /api/v1/admin/trust/appeals?status=open` — fila de recursos.
  - `POST /api/v1/admin/trust/appeals/{id}/decide` — aprova recurso (republica anúncio) ou mantém decisão.
  - `GET /api/v1/admin/trust/prohibited-terms` / `POST` / `PUT /{id}` / `DELETE /{id}` / `GET /{id}/history` — gestão versionada da lista de proibidos (`RN-TNS-02`).
  - `GET /api/v1/admin/trust/sanctions` / `POST /api/v1/admin/trust/sanctions` — consulta e aplicação de sanções graduais (`warning`, `listing_limit`, `suspension`, `ban`).
  - `GET /api/v1/admin/trust/risk-signals?accountId=...` — histórico de sinais de risco da conta.

### 6.3 Banco de dados (`schema trust`, migração `InitialTrust`)
- `trust.prohibited_terms` (`id`, `term`, `normalized_term`, `category_group`, `severity`, `reason_message`, `active`, `version`, `created_at`, `updated_at`)
- `trust.prohibited_term_history` (`id`, `term_id`, `version`, `action`, `actor_account_id`, `snapshot_json`, `occurred_at`)
- `trust.moderation_cases` (`id`, `target_type`, `target_id`, `owner_account_id`, `source`, `rule_code`, `summary`, `evidence_json`, `priority`, `status`, `sla_due_at`, `created_at`, `resolved_at`)
- `trust.moderation_decisions` (`id`, `case_id`, `target_type`, `target_id`, `actor_account_id`, `action`, `rule_code`, `reason`, `evidence_json`, `decided_at`)
- `trust.reports` (`id`, `target_type`, `target_id`, `reporter_account_id`, `reason`, `details`, `status`, `created_at`, índice único em `(target_type, target_id, reporter_account_id)`)
- `trust.appeals` (`id`, `account_id`, `target_type`, `target_id`, `case_id`, `justification`, `status`, `resolution_note`, `decided_by_account_id`, `created_at`, `decided_at`)
- `trust.account_sanctions` (`id`, `account_id`, `kind`, `reason`, `actor_account_id`, `expires_at`, `active`, `created_at`)
- `trust.ban_identifiers` (`id`, `sanction_id`, `kind`, `value_hash`, `created_at`, índice único em `(kind, value_hash)`)
- `trust.risk_signals` (`id`, `account_id`, `kind`, `severity`, `details_json`, `occurred_at`)

### 6.4 Frontend (`apps/backoffice` + `apps/web`)
- **Backoffice (`apps/backoffice` — `F4-WEB-02`)**:
  - Nova aba **Moderação** (`TrustAdmin.tsx`) com subseções:
    1. **Fila humana (SLA)**: casos pendentes (`price_anomaly`, `reports_threshold`, `review_term`) mostrando tempo restante/estourado de SLA, evidências e botões **Aprovar**, **Recusar**, **Banir anunciante**.
    2. **Recursos**: pedidos de revisão abertos por anunciantes com **Aprovar recurso** e **Manter recusa**.
    3. **Lista de proibidos**: cadastro, edição, desativação e visualização de versão/histórico (`RN-TNS-02`).
    4. **Sanções**: listagem e aplicação manual de aviso/suspensão/banimento.
- **Site (`apps/web`)**:
  - Em `/desapega/[slug]`: botão **Denunciar anúncio** com formulário simples (motivo + detalhe) para usuários autenticados.
  - Em `/meus-anuncios`: exibe o motivo da recusa/análise e botão **Pedir revisão (recurso)** quando o anúncio estiver `rejected` ou `under_review`.

### 6.5 Segurança e LGPD
- `trust.ban_identifiers` armazena apenas **SHA-256** (com normalização canônica) de telefone, CPF e `deviceId`, nunca dados pessoais em texto claro.
- Denunciantes nunca são revelados ao anunciante denunciado.
- Toda decisão humana exige permissão explícita `trust.moderate` / `trust.manage` e grava em `IAuditTrail`.

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| RN-TNS-01..07 | Unidade (`Trust.UnitTests`) | Normalização de texto, detecção de termos proibidos, cálculo de mediana e anomalia de preço (`CA-TNS-01`), detector de golpes/links/telefones (`CA-TNS-02`), cálculo de SLA e hashes de banimento |
| CA-TNS-01 | Integração (`TrustTests`) | `CA_TNS_01_Preco_muito_abaixo_da_mediana_vai_para_fila_humana` |
| CA-TNS-02 | Integração (`TrustTests`) | `CA_TNS_02_Mensagem_pagamento_fora_emite_alerta_sem_bloquear_e_grava_sinal` |
| CA-TNS-03 | Integração (`TrustTests`) | `CA_TNS_03_Termo_proibido_recusa_anuncio_e_lista_e_versionada_no_backoffice` |
| CA-TNS-04 | Integração (`TrustTests`) | `CA_TNS_04_Tres_denuncias_distintas_despublicam_e_recurso_aprovado_republica` |
| CA-TNS-05 | Integração (`TrustTests`) | `CA_TNS_05_Banimento_impede_novo_cadastro_por_telefone_cpf_e_dispositivo` |
| CA-TNS-06 | Integração (`TrustTests`) | `CA_TNS_06_Volume_mensal_de_vendas_PF_avisa_em_N_e_bloqueia_em_2N` |
| CA-TNS-07 | Integração (`TrustTests`) | `CA_TNS_07_Isolamento_e_permissoes_de_moderacao` |
| Arquitetura | Arquitetura (`ArchitectureTests`) | `Trust` só referencia `*.Contracts`, domínio puro, handlers internos e selados |
| E2E Fluxo 10 | Playwright (`e2e/tests/moderacao-trust.spec.ts`) | Anúncio com termo proibido recusado; anúncio válido recebe 3 denúncias e sai da vitrine; anunciante abre recurso em `/meus-anuncios`; operadora aprova recurso no Backoffice e anúncio volta à vitrine |

## 8. Tarefas
- [x] BE adicionar contratos `IListingModerationCallback` (em `Listings`) e `IBanRegistry` / `IAccountEnforcement` (em `Identity`)
- [x] BE criar módulo `Trust` (`Contracts`, `Domain`, `Application`, `Infrastructure`, `TrustDbContext`, migração `InitialTrust`, seed de termos proibidos de `docs/03 §5.6`), registrar no `ModuleCatalog` / `Mawi.Market.sln` e conceder `trust.moderate`/`trust.manage` à operadora demo em `DemoData`
- [x] BE `Trust.UnitTests` (6/6), `TrustTests` (`CA_TNS_01..07`, 7/7) e `ArchitectureTests` (55/55)
- [x] FE regenerar `@mawi-market/api-client`, adicionar chaves `trust.*` em `@mawi-market/i18n`, criar aba **Moderação** (`TrustAdmin.tsx`) em `apps/backoffice` e adicionar denúncia (`/desapega/[slug]`) + recurso (`/meus-anuncios`) em `apps/web`
- [x] QA E2E `e2e/tests/moderacao-trust.spec.ts` (Fluxo 10, 1/1), `dotnet test` (181/181 integração) e `turbo run lint typecheck test` (39/39)
- [x] DOCS fechar `SPEC-TNS-001`, `docs/specs/README.md` e `docs/90-roadmap-checklists.md` (`F4-BE-03` e `F4-WEB-02`)

## 9. Decisões aprovadas (2026-12-16)
1. **Limiar de preço suspeito (`CA-TNS-01`)**: **aprovado** — preço ≤ 25% da mediana da categoria (≥ 75% abaixo, amostra ≥ 3) ou abaixo dos pisos de referência de alto valor (iPhone/MacBook/PS5) envia para fila humana (`UnderReview`).
2. **Parâmetros de denúncias e habitualidade PF (`RN-TNS-03` / `RN-TNS-07`)**: **aprovado** — 3 denúncias de usuários distintos despublicam automaticamente; habitualidade PF com `N = 5` vendas/30 dias (aviso) e `2N = 10` vendas (exige plano profissional), parametrizáveis em `TrustOptions`.
3. **Escopo Backoffice nesta etapa (`F4-WEB-02`)**: **aprovado** — aba **Moderação** entregue no Backoffice (`TrustAdmin.tsx`) + denúncia/recurso no `apps/web` e validada no E2E Fluxo 10.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-16 | 0.1 | Proposta inicial do módulo `trust` (`F4-BE-03` + `F4-WEB-02`, Etapa 19) | Antigravity |
| 2026-12-16 | 1.0 | Implementação concluída: módulo `Trust`, integração com `Listings`/`Identity`, aba Moderação no Backoffice, denúncia/recurso no Web, 6/6 unit, 7/7 integração (`CA_TNS_01..07`), 55/55 arquitetura, 39/39 turbo e E2E Fluxo 10 (`moderacao-trust.spec.ts`) | Antigravity |
