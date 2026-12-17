# SPEC-SEL-001 — Cadastro, verificação e equipe da loja

Status: Aprovada (dono do produto, 2026-12-14)
Módulo: `sellers` · Fase: F1 (F1-BE-02, F1-WEB-01, F1-WEB-02) · Autor: Claude · Data: 2026-12-14
Specs relacionadas: [docs/20 §20.2](../20-nucleo.md), [SPEC-IDN-001](SPEC-IDN-001-login-e-conta.md), [SPEC-GEO-001](SPEC-GEO-001-cidades-enderecos-areas.md), [SPEC-TAX-001](SPEC-TAX-001-categorias.md)

## 1. Contexto e problema
Para lançar a Entrega (ADR-006) precisamos de lojas reais e verificadas: restaurantes e revendas de água e gás. O consumidor precisa saber quem vende (CDC e Decreto 7.962/2013), e o MAWI precisa garantir que gás só seja vendido por revenda autorizada pela ANP. O critério de saída da F1 é **20 lojas âncora cadastradas e verificadas** na cidade piloto.

## 2. Histórias de usuário
- Como **dono de restaurante**, quero cadastrar minha loja com CNPJ e enviar meus documentos pelo celular, para começar a vender.
- Como **dono**, quero convidar minha equipe com papéis diferentes, para cada um ver só o que precisa.
- Como **revenda de gás**, quero cadastrar minha autorização da ANP, para liberar a venda de botijões.
- Como **operador MAWI**, quero revisar e aprovar lojas novas numa fila, para só lojas legítimas aparecerem.
- Como **dono**, quero ser avisado antes de uma licença vencer, para não ter a categoria suspensa.

## 3. Regras de negócio
- RN-SEL-01: Categoria regulada só fica disponível com a licença válida; aviso 30 dias antes e **suspensão da categoria** no vencimento.
- RN-SEL-02: Loja com sócio ou CPF bloqueado por fraude não é aprovada.
- RN-SEL-03: Papéis: **dono, gerente, atendente, cozinha/expedição, financeiro**. Só o dono altera dados de recebimento e a equipe com papel de dono/gerente.
- RN-SEL-04: Loja nova passa por **revisão humana** antes de ficar visível (SLA de 24 h úteis). Estados: Rascunho → Em análise → Aprovada | Pendente de ajuste | Recusada; Aprovada → Suspensa.
- RN-SEL-05: CNPJ validado por dígito e consultado em base pública (situação **ativa**); razão social e CNAE preenchidos pela consulta.
- RN-SEL-06: Uma conta pode ser membro de várias lojas; cada ação no portal é feita **em nome de uma loja** (cabeçalho `X-Seller-Id`, já existente).
- RN-SEL-07: Nível L1 exige também a **subconta aprovada no PSP** (quando o ADR-005 for decidido); até lá a loja fica "Aprovada — recebimento pendente" e não vende.
- RN-SEL-08: A loja só fica visível em cidade **aberta** (SPEC-GEO-001, RN-GEO-03).

## 4. Critérios de aceite
- CA-SEL-01: **Dado** uma farmácia sem AFE cadastrada, **quando** tenta publicar um medicamento, **então** recebe `sellers.license_required` e o item não é publicado.
- CA-SEL-02: **Dado** uma licença vencendo hoje, **quando** a rotina diária roda, **então** a categoria fica suspensa e a loja é notificada.
- CA-SEL-03: **Dado** um CNPJ com situação "baixada", **quando** o dono cadastra a loja, **então** recebe `sellers.cnpj_inactive`.
- CA-SEL-04: **Dado** uma loja em análise, **quando** um consumidor busca na cidade, **então** a loja não aparece.
- CA-SEL-05: **Dado** um atendente, **quando** tenta alterar os dados de recebimento, **então** recebe 403 `sellers.role_forbidden`.
- CA-SEL-06: **Dado** um convite enviado para um telefone, **quando** a pessoa entra com esse telefone e aceita, **então** vira membro com o papel do convite.
- CA-SEL-07: **Dado** uma revenda de gás com autorização ANP válida aprovada pelo operador, **quando** cadastra "Gás P13", **então** o item pode ser publicado.
- CA-SEL-08: **Dado** uma licença vencendo em 30 dias, **quando** a rotina diária roda, **então** dono e gerentes recebem o aviso (uma vez).

## 5. Fora do escopo
- Vendedor PF do Desapega (níveis V0/V1) — F4.
- Farmácia (AFE, CRF, receitas) — F7; o mecanismo de licenças já atende, só faltam as regras da categoria.
- Contrato e onboarding no PSP — depende do ADR-005.

## 6. Plano técnico
### 6.1 Domínio
- `Seller` (raiz): CNPJ (VO existente), razão social, nome fantasia, CNAE, endereço da loja, telefone público, logo/capa, cidade, status de revisão, nível (L1/L2), histórico de decisões.
- `Membership`: conta + loja + papel; `Invitation` (telefone, papel, expira em 7 dias).
- `License`: tipo (ANP_REVENDA_GLP, ALVARA, LICENCA_SANITARIA, AFE, CRF), número, arquivo, validade, status (Em análise, Válida, Vencida, Recusada).
- Eventos: `SellerSubmitted`, `SellerApproved`, `SellerSuspended`, `LicenseExpiring`, `LicenseExpired`.
### 6.2 Aplicação
`CreateSeller`, `UpdateSeller`, `SubmitForReview`, `InviteMember`, `AcceptInvitation`, `ChangeRole`, `RemoveMember`, `AddLicense`; operador: `ApproveSeller`, `RequestChanges`, `RejectSeller`, `SuspendSeller`, `ReviewLicense`; rotina diária `CheckLicenseExpirations`.
### 6.3 API
| Método | Rota | Permissão | Resposta |
|---|---|---|---|
| POST | `/api/v1/me/sellers` | autenticado | 201 |
| GET/PATCH | `/api/v1/seller/profile` | membro (dono/gerente p/ editar) | 200 |
| POST | `/api/v1/seller/submit` | dono | 202 |
| GET/POST/DELETE | `/api/v1/seller/members`, `/invitations` | dono/gerente | 200/201/204 |
| GET/POST | `/api/v1/seller/licenses` | dono/gerente | 200/201 |
| GET | `/api/v1/admin/sellers?status=` | `sellers.review` | 200 |
| POST | `/api/v1/admin/sellers/{id}/approve` \| `request-changes` \| `reject` \| `suspend` | `sellers.review` | 204 |
| GET | `/api/v1/public/sellers/{slug}` | anônimo | 200 (só aprovada e em cidade aberta) |
### 6.4 Banco
Schema `sellers`: `sellers` (único por CNPJ), `memberships`, `invitations`, `licenses`, `review_decisions`. Documentos no armazenamento S3 com URL assinada.
### 6.5 Integrações e eventos
Porta `ICnpjLookup` (BrasilAPI/ReceitaWS no piloto, com cache). Publica eventos para `catalog` (suspender itens da categoria), `notifications` e `audit`.
### 6.6 Frontend
Portal do Parceiro (web) e MAWI Parceiro (app): assistente "Cadastrar loja" (CNPJ → dados → endereço → logo → categorias → licenças → enviar), tela da equipe, tela de licenças com validade. Backoffice: fila de revisão com documentos lado a lado e decisão com motivo.
### 6.7 Segurança e LGPD
Documentos só para dono/gerente e operadores com `sellers.review`. Toda decisão do operador registrada (quem, quando, motivo).
### 6.8 Observabilidade
Tempo na fila de revisão (alerta acima de 24 h úteis), lojas por status por cidade.

## 7. Plano de testes
| CA | Tipo | Nome do teste |
|---|---|---|
| CA-SEL-01..08 | Integração (API) | `CA_SEL_0x_...` |
| Todos os endpoints `/seller/*` | Suíte de isolamento entre vendedores | automática |
| Cadastro completo | E2E (Playwright) | `seller-onboarding` |

## 8. Tarefas
- [x] BE módulo `sellers` + rotina diária de licenças (`LicenseExpirationJob`, a cada 24 h)
- [x] BE token do Portal/App do Parceiro com as lojas da tabela de membros (`ISellerDirectory`); o papel é lido do banco a cada ação
- [ ] FE assistente de cadastro — **feito na web** (CNPJ → dados e endereço → enviar; abas Equipe, Licenças, Recebimento). O app MAWI Parceiro agora inicia o cadastro com CNPJ quando a conta não possui lojas. **Falta:** concluir no app endereço, logo/capa e categorias.
- [x] FE fila de revisão no backoffice (lista por situação, detalhe, aprovar/pedir ajuste/recusar/suspender, aprovar/recusar licença)
- [x] QA testes da seção 7 — 14 unitários de domínio, 11 de integração (`SellersTests`), suíte de isolamento cobrindo os 13 endpoints `/seller/*`, E2E `seller-onboarding`
- [x] BE upload de documentos (S3) — v1.5: PDF/JPEG/PNG de até 10 MB conferidos pelo conteúdo; download por rota autorizada (ver histórico)
- [ ] BE consulta real de CNPJ — adaptador BrasilAPI escrito (`Sellers:CnpjProvider=brasilapi`) mas **não testado contra o serviço**; dev e testes usam o simulador

### Notas de implementação (v1.1)
- **CA-SEL-01 e CA-SEL-07** dependem do catálogo: o módulo sellers expõe `ISellerDirectory.HasValidLicenseAsync`, já testado; o bloqueio do item (`sellers.license_required`) foi ligado pela SPEC-CAT-001 v1.1 (teste `CA_CAT_04_...`).
- **CA-SEL-04**: a vitrine pública (`/public/sellers/{slug}`) só mostra loja aprovada. Desde a SPEC-GEO-001 v1.1 também exige cidade **aberta** (RN-SEL-08, teste `RN_SEL_08_...`); a busca por cidade entra com a busca.
- **CA-SEL-02/08**: a rotina publica `LicenseExpired`/`LicenseExpiring` no Outbox; o envio do aviso fica com o módulo de notificações (ainda não existe); a suspensão dos itens é feita pelo catálogo desde a SPEC-CAT-001 v1.1 (teste `RN_CAT_05_...`).
- **RN-SEL-02** (sócio/CPF bloqueado) não é verificada automaticamente ainda: o operador decide na revisão.
- **RN-SEL-07** (subconta no PSP) aguarda o ADR-005; até lá "dados de recebimento" é uma chave Pix guardada para o dono (CA-SEL-05 testado com ela). Níveis L1/L2 ainda não existem.
- A rotina diária supõe **uma instância** da API: duas rodando juntas podem repetir o aviso de 30 dias (visto em teste). Antes de escalar, usar trava (advisory lock) ou agendador único.
- Convite: o envio por WhatsApp sai pelo evento `MemberInvited` quando houver notificações; hoje a pessoa vê o convite ao entrar no portal com o telefone convidado.
- Depois de cadastrar a loja ou aceitar um convite, o portal renova o token para trazer a loja nova. Quem é removido da equipe perde o acesso na hora nas ações do módulo sellers; nas de outros módulos, em até 15 min (validade do token).

## 9. Pontos em aberto
1. Quais **categorias da Entrega no piloto** exigem alvará/licença sanitária na sua cidade? (Depende da cidade piloto, F0-PR-02.)
2. Aceitar **MEI** com CPF do titular em vez de CNPJ? Proposta: sim, MEI tem CNPJ — exigir CNPJ sempre.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-14 | 0.1 | Rascunho inicial | Claude |
| 2026-12-14 | 1.0 | Aprovada pelo dono do produto; pontos em aberto seguem pendentes sem bloquear o início | Dono do produto |
| 2026-12-14 | 1.1 | Implementação parcial (ver §8 e notas). Rotas como na §6.3, mais `GET /me/sellers`, `GET /me/invitations`, `POST /me/invitations/{id}/accept`, `PUT /seller/payout`, `GET /admin/sellers/{id}` e aprovação/recusa de licença | Claude |
| 2026-12-14 | 1.2 | RN-SEL-08 ligada com a SPEC-GEO-001: vitrine só em cidade aberta | Claude |
| 2026-12-15 | 1.3 | RN-SEL-01 completa: licença vencida tira do ar os itens das categorias reguladas (SPEC-CAT-001); `ISellerDirectory` ganhou `FindVisibleBySlugAsync` e `IsMemberAsync` | Claude |
| 2026-12-15 | 1.4 | Papel `courier` (entregador da loja) na equipe, para a SPEC-DLV-001: convidado por telefone como os outros papéis, sem acesso ao portal; só vê as entregas atribuídas a ele | Claude |
| 2026-12-15 | 1.5 | Documento da licença: `POST/GET /seller/licenses/{id}/document` (dono/gerente) e `GET /admin/sellers/{id}/licenses/{licenseId}/document` (`sellers.review`). **Divergência da §6.4**: em vez de URL assinada, o arquivo passa pela API (chave privada no S3, `Cache-Control: private, no-store`), para a autorização ser a mesma das outras rotas e o acesso ficar no registro de acesso. Documento novo em licença recusada volta para análise. Portal: enviar/ver na aba Licenças; backoffice: ver na revisão. Logo/capa da loja seguem pendentes | Claude |
