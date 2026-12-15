# SPEC-AUD-001 — Trilha de auditoria e registros de acesso

Status: Aprovada (dono do produto, 2026-12-14)
Módulo: `audit` · Fase: F1 (F1-BE-06) · Autor: Claude · Data: 2026-12-14
Specs relacionadas: [docs/03 §1](../03-regulatorio.md), [SPEC-IDN-001](SPEC-IDN-001-login-e-conta.md)

## 1. Contexto e problema
O Marco Civil (art. 15) obriga a guardar os **registros de acesso a aplicações por 6 meses** (IP, porta, data/hora). Além disso, ações sensíveis (aprovar loja, mudar regra de categoria, alterar dados de recebimento, bloquear conta) precisam de trilha para suporte, disputas e LGPD.

## 2. Histórias de usuário
- Como **MAWI**, quero cumprir ordens judiciais de fornecimento de registros, para estar em conformidade com a lei.
- Como **operador**, quero ver quem alterou o quê numa loja, para resolver chamados e fraudes.
- Como **dono de loja**, quero ver o histórico de ações da minha equipe, para controlar o acesso.

## 3. Regras de negócio
- RN-AUD-01: Todo acesso autenticado e toda publicação registram conta, IP, porta de origem, data/hora (UTC) e aparelho; retenção de **6 meses**, depois apagados automaticamente.
- RN-AUD-02: Ações sensíveis geram evento de auditoria imutável: quem, em nome de qual loja, o quê, quando, antes/depois (sem dados sensíveis em claro).
- RN-AUD-03: Ninguém edita ou apaga registros dentro do prazo (só a rotina de expiração).
- RN-AUD-04: Consulta aos registros de acesso só por operadores com `audit.legal`, e cada consulta também é registrada.
- RN-AUD-05: O dono vê a trilha da própria loja (ações da equipe), não os registros de acesso de outras pessoas.

## 4. Critérios de aceite
- CA-AUD-01: **Dado** um login, **quando** concluído, **então** existe registro com IP, porta e data/hora.
- CA-AUD-02: **Dado** registros com mais de 6 meses, **quando** a rotina diária roda, **então** são apagados e os mais novos permanecem.
- CA-AUD-03: **Dado** um operador sem `audit.legal`, **quando** consulta registros de acesso, **então** recebe 403.
- CA-AUD-04: **Dado** um gerente que muda o preço de um item, **quando** o dono abre a trilha da loja, **então** vê quem mudou, quando e o preço anterior.
- CA-AUD-05: **Dado** uma requisição atrás do proxy/CDN, **quando** registrada, **então** o IP e a porta são os do cliente (cabeçalhos confiáveis do proxy), não os do proxy.

## 5. Fora do escopo
- Relatório de impacto (RIPD) e painel do titular (exportar meus dados) — documento jurídico e F6.

## 6. Plano técnico
### 6.1 Domínio
`AccessLog` (somente inserção), `AuditEntry` (somente inserção). Sem agregados editáveis.
### 6.2 Aplicação
Middleware de registro de acesso (assíncrono, em lote); `IAuditTrail.Record(...)` chamado pelos casos de uso sensíveis; consultas `SearchAccessLogs` (legal) e `GetSellerAuditTrail`.
### 6.3 API
| Método | Rota | Permissão | Resposta |
|---|---|---|---|
| GET | `/api/v1/admin/access-logs?account=&from=&to=` | `audit.legal` | 200 |
| GET | `/api/v1/admin/audit?entity=` | `audit.read` | 200 |
| GET | `/api/v1/seller/audit` | dono | 200 |
### 6.4 Banco
Schema `audit`: `access_logs` (particionada por mês; apagar = derrubar partição), `audit_entries` (`seller_id` opcional). Permissões de banco: o usuário da aplicação só insere e lê.
### 6.5 Integrações
Consome eventos de `identity`, `sellers`, `taxonomy`, `catalog`.
### 6.6 Frontend
Backoffice: busca de registros (legal) e trilha por entidade. Portal do Parceiro: "Atividade da equipe".
### 6.7 Segurança e LGPD
IP é dado pessoal: acesso restrito, finalidade legal. Configurar `ForwardedHeaders` só com os proxies conhecidos.
### 6.8 Observabilidade
Atraso da gravação em lote; tamanho das partições.

## 7. Plano de testes
| CA | Tipo | Nome do teste |
|---|---|---|
| CA-AUD-01..05 | Integração | `CA_AUD_0x_...` |

## 8. Tarefas
- [x] BE módulo `audit`, particionamento e rotina de expiração (`access_logs` particionada por mês + partição padrão; `AccessLogRetentionJob` diário cria as partições dos próximos 2 meses, derruba as vencidas e apaga o resto antigo)
- [x] BE middleware de acesso e chamadas de auditoria nos módulos da F1 (identity e sellers; taxonomy e catalog entram com as specs deles)
- [x] FE telas no backoffice (aba "Registros de acesso" e trilha no detalhe da loja) e no portal (aba "Atividade", só o dono)
- [x] QA testes da seção 7 — `AuditTests` (CA_AUD_01..05 e RN_AUD_03), suíte de isolamento cobrindo `/seller/audit`, passo de atividade no E2E `seller-onboarding`
- [ ] OPS usuário de banco da aplicação só com INSERT/SELECT no schema `audit` (hoje dev e testes usam um único usuário; os gatilhos já impedem alterar e apagar)
- [ ] OPS lista dos proxies/CDN confiáveis (`ForwardedHeaders:KnownProxies`/`KnownNetworks`) e cabeçalho com a porta de origem — depende do F0-OP-04

### Notas de implementação (v1.1)
- **Gravação da trilha:** `IAuditTrail.Record(...)` é chamado pelo caso de uso **antes** de salvar; a entrada vai no Outbox do próprio módulo, na mesma transação da mudança, e o módulo audit a grava ao consumir o evento (id da entrada = id do evento, então reentrega não duplica). A trilha aparece alguns segundos depois da ação.
- **Registros de acesso:** o middleware registra toda requisição autenticada (método e caminho, sem query string); o login e a renovação de sessão são registrados pelo módulo identity. A gravação é em lote (fila em memória, a cada ~1 s). **Risco aceito:** se a API cair com registros na fila, os últimos segundos se perdem; se o banco falhar na gravação, o lote é descartado e o erro vai para o log.
- **"Toda publicação" (RN-AUD-01):** coberta pelo registro de toda requisição autenticada; anúncios e avaliações ainda não existem.
- **Imutabilidade (RN-AUD-03):** gatilhos no banco recusam UPDATE, DELETE e TRUNCATE em `audit_entries` e `access_logs`; só a rotina de expiração apaga, liberando a trava na própria transação (`SET LOCAL mawi.audit_expiring`).
- **Retenção:** mínimo de 6 meses; como a expiração derruba partições mensais inteiras, um registro pode ficar até ~7 meses. A trilha de ações (`audit_entries`) não expira.
- **Partição padrão:** recebe o que chega antes de a rotina criar a partição do mês. Se a rotina ficar parada mais de 2 meses, a partição do mês não é criada (a padrão já tem linhas desse período) e os registros seguem na padrão: a expiração ainda os apaga, só que linha a linha.
- **CA-AUD-04:** sem o catálogo, o teste usa o nome da loja alterado pelo gerente em vez do preço do item; o preço entra com a SPEC-CAT-001.
- **CA-AUD-05:** testado com `X-Forwarded-For` no formato `IP:porta`. Qual cabeçalho o CDN de produção manda com a porta de origem ainda não está decidido.
- **Dado sensível:** chave Pix e telefone de convidado vão mascarados na trilha (só os 4 últimos caracteres).
- **Rotas:** `GET /admin/audit` usa `sellerId` e/ou `entityId` (no lugar de `entity`); `GET /admin/access-logs` aceita o id da conta ou o telefone, com período padrão dos últimos 6 meses. A rotina de licenças (sistema) ainda não grava trilha; os eventos dela ficam no Outbox de sellers.
- **Demonstração:** jurídico fictício (11) 90000-0002 (`audit.legal`); a operadora (11) 90000-0001 ganhou `audit.read`.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-14 | 0.1 | Rascunho inicial | Claude |
| 2026-12-14 | 1.0 | Aprovada pelo dono do produto; pontos em aberto seguem pendentes sem bloquear o início | Dono do produto |
| 2026-12-14 | 1.1 | Implementada (ver §8 e notas); filtros de `/admin/audit` ajustados; pendências de operação listadas | Claude |
