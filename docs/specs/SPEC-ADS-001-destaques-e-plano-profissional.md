# SPEC-ADS-001 — Módulo `ads`: destaques de anúncio e plano profissional no Desapega

Status: **Aprovada · implementada (v1.0)** (dono do produto, 2026-12-16)
Módulo: `ads` (integrado com `listings`, `search`, `payments`, `trust`, `audit`, `web` e `backoffice`) · Fase: F4 — Desapega (Bloco C — Etapa 22, `F4-BE-05`) · Autor: Antigravity · Data: 2026-12-16
Specs relacionadas: [docs/30-classificados.md](../30-classificados.md) (§6 `RN-CLS-12..13`), [docs/02-modelo-negocio.md](../02-modelo-negocio.md) (`R6`, `R7`, `RN-BIZ-01`, `RN-BIZ-06`), [SPEC-CLS-001](SPEC-CLS-001-ciclo-do-anuncio.md), [SPEC-TNS-001](SPEC-TNS-001-confianca-moderacao-e-denuncias.md), [SPEC-PAY-001](SPEC-PAY-001-pagamentos.md)

## 1. Contexto e problema
Pelo modelo de negócio (`docs/02`, `RN-BIZ-06`), anunciar no Desapega entre pessoas físicas é grátis até o limite de anúncios ativos; a receita do Desapega vem de **destaques (`R6`)** e do **Plano Profissional (`R7`)** (para revendas de veículos, imobiliárias e anunciantes frequentes acima do limite PF `RN-TNS-07`).

Como o provedor de pagamento real ainda depende da escolha do PSP (`ADR-005`), este módulo usa a mesma porta desacoplada de cobrança (`IPaymentGateway` / `SimulatedPsp` já usada em `SPEC-PAY-001`), de modo que todo o ciclo de compra, ativação por confirmação de pagamento, transparência ("Destaque"), perda por moderação vs estorno por erro do sistema e limites profissionais funcione ponta a ponta agora e troque apenas o adaptador quando o `ADR-005` for fechado.

## 2. Histórias de usuário
- **US-ADS-01 (Impulsionar anúncio — `R6`)**: como **anunciante**, quero comprar um destaque para o meu anúncio publicado: **Subir** (volta ao topo da ordenação por data e funciona também como renovação paga após a 1ª renovação grátis), **Destaque na categoria** (7 dias no topo + selo) ou **Vitrine da home** (3 dias no carrossel da home da cidade).
- **US-ADS-02 (Plano Profissional — `R7`)**: como **anunciante frequente ou revenda**, quero assinar o Plano Profissional mensal para ter limite ampliado de anúncios ativos, selo profissional, painel de estatísticas/leads e liberação do teto PF (`RN-TNS-07`).
- **US-ADS-03 (Transparência e regra de moderação — `RN-CLS-12..13`)**: como **visitante**, quero ver claramente o selo **"Destaque"** em anúncios impulsionados; como **plataforma**, se a moderação despublicar um anúncio por violação, o destaque expira **sem reembolso**, mas se houver recusa/falha por erro do sistema, o valor é reembolsado automaticamente.

## 3. Regras de negócio
- **RN-ADS-01 (Catálogo de pacotes versionado — `RN-BIZ-01`)**: preços e durações configuráveis por pacote (com tabela padrão inicial: `bump` R$ 9,90 efeito imediato; `category_highlight` R$ 29,90 por 7 dias; `home_showcase` R$ 49,90 por 3 dias; `pro_monthly` R$ 99,90 por 30 dias — 50 anúncios ativos por categoria / 200 no total). Alterar o preço futuro nunca muda compras passadas.
- **RN-ADS-02 (Ativação apenas após confirmação de pagamento)**: compra cria `AdOrder` em `PendingPayment` com cobrança Pix simulada (idempotente). Só após confirmação do pagamento o destaque é ativado (`Active` com `StartsAt`/`EndsAt`) e:
  - `bump`: atualiza `BumpedAt` no anúncio e reindexa no `search` (volta ao topo por data; se o anúncio já usou a renovação grátis `RN-CLS-02`, estende validade +60 dias).
  - `category_highlight`: ativa selo + `boost_rank` no topo da categoria por 7 dias.
  - `home_showcase`: entra no carrossel público `GET /api/v1/public/ads/showcase?city=...` por 3 dias.
  - `pro_monthly`: ativa `ProfessionalSubscription` de 30 dias, eleva limite de anúncios em `listings` (`IProfessionalPlanDirectory`) e libera bloqueio `RN-TNS-07` em `trust`.
- **RN-CLS-12 (Transparência)**: todo anúncio com destaque ativo exibe explicitamente `isHighlighted = true` e selo **"Destaque"** na vitrine, na busca e no detalhe.
- **RN-CLS-13 (Moderação vs erro do sistema)**:
  - Ao consumir `ListingModerationDecidedIntegrationEvent` com `Action` in (`reject`, `remove`, `ban_owner`): qualquer destaque ativo daquele anúncio é cancelado (`CancelledByModeration`) **sem reembolso**, registrado em auditoria.
  - Em erro de ativação/sistema ou estorno operacional por erro da plataforma (`POST /api/v1/admin/ads/orders/{id}/refund-system-error`): dispara reembolso total e marca `RefundedSystemError`.
- **Painel de estatísticas e leads (`R7`)**: contabiliza visualizações públicas (`RecordListingView`) e conversas iniciadas (`ChatMessageSentIntegrationEvent`) por anúncio, exibindo o painel de desempenho para assinantes do Plano Profissional.

## 4. Critérios de aceite (viram testes)
- **CA-ADS-01 (Compra e ativação de destaque com selo `RN-CLS-12`)**: **Dado** um anúncio publicado, **quando** o anunciante compra `category_highlight` e o pagamento é confirmado, **então** o destaque fica ativo por 7 dias, aparece com selo `Destaque` (`isHighlighted = true`) na vitrine/busca e no topo dos resultados.
- **CA-ADS-02 (Vitrine da home e Subir)**: **Dado** uma compra confirmada de `home_showcase`, **então** o anúncio aparece em `/api/v1/public/ads/showcase` durante 3 dias; **dado** um `bump` confirmado, **então** o anúncio sobe ao topo por data (e estende validade quando renovação grátis já foi usada).
- **CA-ADS-03 (Plano Profissional amplia limites e libera `RN-TNS-07`)**: **Dado** um anunciante com assinatura `pro_monthly` ativa, **então** seu limite de anúncios ativos sobe para o teto profissional, o bloqueio de habitualidade PF (`RN-TNS-07`) não se aplica e ele acessa o painel de leads/estatísticas.
- **CA-ADS-04 (Perda sem reembolso por moderação vs reembolso por erro — `RN-CLS-13`)**: **Dado** um anúncio com destaque ativo recusado/removido pela moderação, **então** o destaque é cancelado **sem reembolso**; **dado** estorno por erro do sistema, **então** o reembolso é registrado e auditado.
- **CA-ADS-05 (Isolamento)**: anunciante A não compra destaque em anúncio de B nem vê pedidos/estatísticas de B (`404`).

## 5. Fora de escopo desta etapa
- Integração com PSP real / recorrência de cartão (aguarda `ADR-005`; usa o adaptador simulado com o mesmo contrato).
- Importação XML de revendas de veículos/imobiliárias (fase seguinte de expansão profissional).

## 6. Desenho técnico
- Novo módulo **`Ads`** (`Mawi.Market.Modules.Ads.{Contracts,Domain,Application,Infrastructure}`, schema `ads`, migração `InitialAds`).
- Contratos expostos em `Ads.Contracts`: `IListingBoostDirectory` (consumido por `Listings` e `Search` para expor `isHighlighted` / `boostRank` / selo profissional) e `IProfessionalPlanDirectory` (consumido por `Listings` e `Trust` para limites ampliados e isenção do bloqueio PF `RN-TNS-07`).
- Endpoints:
  - Público: `GET /api/v1/public/ads/plans`, `GET /api/v1/public/ads/showcase?city=...`.
  - Anunciante (`/api/v1/me/ads/*`): `POST /orders` (criar pedido de destaque ou plano), `POST /orders/{id}/confirm-simulated` (dev/test), `GET /orders`, `GET /subscription`, `GET /stats`.
  - Backoffice (`/api/v1/admin/ads/*` — `ads.manage`): `POST /orders/{id}/refund-system-error`.
- Frontend (`apps/web`): botões **Impulsionar** em `/meus-anuncios`, selo **Destaque** em `/desapega`, carrossel de **Vitrine** no topo de `/desapega`, e aba/página `/desapega/profissional` com estatísticas e assinatura.

## 7. Plano de testes
- Unidade (`Ads.UnitTests`), Integração (`AdsTests` — `CA_ADS_01..05`), Arquitetura (`ArchitectureTests`) e E2E (`e2e/tests/desapega-destaques.spec.ts`).

## 8. Tarefas
- [x] BE criar módulo `Ads` (`Contracts`, `Domain`, `Application`, `Infrastructure`, migração `InitialAds`), integrar `IListingBoostDirectory`/`IProfessionalPlanDirectory` com `Listings`, `Search` e `Trust`
- [x] BE `Ads.UnitTests`, `AdsTests` (`CA_ADS_01..05`) e `ArchitectureTests`
- [x] FE regenerar `@mawi-market/api-client`, adicionar chaves `ads.*`, selo **Destaque** + carrossel em `/desapega`, impulsionamento em `/meus-anuncios` e página `/desapega/profissional`
- [x] QA E2E `e2e/tests/desapega-destaques.spec.ts`, `dotnet test` e `turbo run lint typecheck test`
- [x] DOCS fechar `SPEC-ADS-001`, `docs/specs/README.md` e `docs/90-roadmap-checklists.md` (`F4-BE-05`)

## 9. Decisões fechadas (aprovadas pelo dono do produto em 2026-12-16)
1. **Cobrança via PSP simulado até `ADR-005`**: todo o fluxo de compra/confirmação/reembolso funciona ponta a ponta com adaptador simulado, pronto para plugar o PSP escolhido no `ADR-005`.
2. **Tabela inicial de pacotes (parametrizável em `AdsOptions`)**: Subir R$ 9,90; Destaque na categoria (7 d) R$ 29,90; Vitrine da home (3 d) R$ 49,90; Plano Profissional mensal R$ 99,90 (50 anúncios/cat, 200 total).

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-16 | 0.1 | Proposta inicial do módulo `ads` (`F4-BE-05`, Etapa 22) | Antigravity |
| 2026-12-16 | 1.0 | Implementação concluída e verificada (`Ads` schema `ads` + `InitialAds`, `IListingBoostDirectory` e `IProfessionalPlanDirectory` integrados em `Listings`/`Search`/`Trust`, UI `/desapega` + `/meus-anuncios` + `/desapega/profissional`, `Ads.UnitTests` 4/4, `ArchitectureTests` 61/61, `AdsTests` 5/5, `turbo` 39/39, E2E `desapega-destaques.spec.ts` 1/1) | Antigravity |
