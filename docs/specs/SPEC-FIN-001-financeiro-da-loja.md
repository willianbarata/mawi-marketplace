# SPEC-FIN-001 — Financeiro da loja: extrato, débitos, ajustes, CSV e NFS-e da comissão

Status: **Aprovada · implementada (v1.0)** (aprovada pelo dono em 2026-12-15)
Módulo: `finance` · Fase: F2 (F2-BE-07) · Autor: Antigravity · Data: 2026-12-15
Specs relacionadas: [docs/20 §20.9](../20-nucleo.md), [docs/02](../02-modelo-negocio.md), [docs/03 §4](../03-regulatorio.md), [SPEC-PAY-001](SPEC-PAY-001-pagamentos.md), [SPEC-AUD-001](SPEC-AUD-001-auditoria-e-registros-de-acesso.md)

## 1. Contexto e problema
Hoje o Portal do Parceiro exibe apenas uma lista simples de repasses direto do módulo `payments` (`GET /seller/payouts`), sem filtro por mês, sem exportação contábil, sem ajustes manuais auditados com dupla alçada e sem o fechamento mensal de **NFS-e da comissão**.

Pelo modelo de negócio ([docs/02](../02-modelo-negocio.md), `RN-BIZ-03`) e pelas obrigações tributárias ([docs/03 §4](../03-regulatorio.md) ⚖️), a loja precisa de um **extrato por pedido e por competência mensal** (bruto, comissão, taxa de processamento, descontos, estornos, ajustes e líquido), visibilidade clara dos **débitos de pedidos pagos na entrega**, relatório mensal em **CSV** e emissão da **NFS-e da comissão** prestada pelo MAWI. Como o provedor fiscal e o parecer tributário (`F0-PR-04`) ainda estão abertos, a emissão de NFS-e nasce atrás da porta `IInvoiceIssuer` com implementação simulada em desenvolvimento.

Atores: A03 loja (**dono** e **financeiro**), operador financeiro do backoffice (`finance.read`, `finance.adjust`, `finance.approve`). Verticais: Entrega na F2; a estrutura do livro-razão atende Lojas (F3) e Desapega protegido (F4) sem refatoração.

## 2. Histórias de usuário
- Como **dono** ou **financeiro da loja**, quero ver o extrato do mês pedido a pedido (bruto, comissão, taxa, estornos, ajustes e líquido) e o saldo de débitos de pagamento na entrega, para conferir o que vou receber e o que devo de comissão.
- Como **dono** ou **financeiro da loja**, quero baixar o **relatório mensal em CSV** para importar na minha contabilidade.
- Como **dono** ou **financeiro da loja**, quero consultar as **NFS-e da comissão** emitidas pelo MAWI em cada mês.
- Como **operador financeiro**, quero lançar um ajuste manual (crédito ou débito) com motivo obrigatório — exigindo aprovação de um **segundo operador** acima de um valor limite — e dar baixa em débitos quitados.
- Como **operador financeiro**, quero rodar a conferência do mês entre o livro-razão e os pagamentos registrados, e disparar a emissão mensal da NFS-e da comissão.

## 3. Regras de negócio
- **RN-FIN-01** (docs/20 §20.9): Ajuste manual (crédito ou débito para a loja) exige **motivo obrigatório** e **aprovação de um segundo operador** (conta diferente de quem criou) quando o valor absoluto ultrapassar o limite configurável (`Finance:DualApprovalThresholdCents`, padrão **R$ 50,00** = 5.000 centavos). Até o limite, o ajuste entra aprovado imediatamente. Todo ajuste, aprovação ou rejeição é gravado na trilha de auditoria (`IAuditTrail`).
- **RN-FIN-02**: O livro-razão (`LedgerEntry`) é **imutável (append-only)**: nenhum lançamento é apagado ou editado. Estornos e correções entram como novos lançamentos ligados ao pedido ou ao ajuste.
- **RN-FIN-03**: Todo lançamento oriundo de evento tem chave de origem única (`source_key`, ex.: `payment:{id}`, `refund:{id}`, `cod_debit:{id}`, `adjustment:{id}`). Reprocessar o mesmo evento nunca duplica linha no extrato.
- **RN-FIN-04** (`RN-BIZ-03`): Cada lançamento registra em centavos: `gross_cents` (bruto), `commission_cents` (comissão MAWI), `processing_fee_cents` (taxa de processamento do PSP — 0 enquanto no PSP simulado), `discount_cents` (descontos aplicados ao financeiro da loja) e `net_cents` (líquido da loja). No resumo do período, a soma dos lançamentos aprovados bate exatamente com os pagamentos, estornos, débitos e ajustes do mês.
- **RN-FIN-05**: Pedidos pagos na entrega geram um lançamento `on_delivery_debit` (`gross_cents` = total do pedido recebido pela loja, `commission_cents` = comissão devida ao MAWI, `net_cents` = `-commission_cents`) e um controle de **débito em aberto** (`open`). Quando quitado (compensado em repasse ou faturado), um operador financeiro registra a quitação (`settled`, com referência e auditoria), zerando o saldo em aberto daquele item.
- **RN-FIN-06** (docs/03 §4 ⚖️): A **NFS-e da comissão** de uma loja na competência `AAAA-MM` tem base na **comissão líquida efetiva** do mês (comissões de pagamentos online + comissões de pagamentos na entrega − comissões estornadas + ajustes de comissão aprovados). Se a comissão líquida for `≤ 0`, não há nota a emitir (`finance.nothing_to_invoice`). A emissão é idempotente por `(seller_id, year_month)` e passa pela porta `IInvoiceIssuer` (implementação `SimulatedInvoiceIssuer` até escolha do provedor fiscal e validação jurídica/contábil).
- **RN-FIN-07**: No Portal do Parceiro, apenas os papéis **Dono (`owner`)** e **Financeiro (`finance`)** acessam extrato, CSV e NFS-e da própria loja (`403` para gerente, atendente, cozinha e entregador). Loja A nunca acessa dados da loja B (filtro global `IOwnedBySeller` + verificação no handler).
- **RN-FIN-08**: A exportação CSV mensal usa UTF-8 com BOM, separador `;` (compatível com Excel pt-BR), valores formatados em reais e coluna de centavos para conferência, neutralizando células que comecem com `=`, `+`, `-`, `@`, `\t` ou `\r` (proteção contra CSV injection).
- **RN-FIN-09**: A conciliação interna compara o total consolidado no livro-razão (`finance`) com o total reportado pelo módulo `payments` (`IPaymentsReconciliation`) na mesma competência e loja, sinalizando divergência com o delta em centavos. (A conciliação externa com o arquivo/API do PSP real entra junto com o ADR-005.)

## 4. Critérios de aceite (viram testes)
- **CA-FIN-01**: **Dado** um pedido pago online (Pix ou cartão) de R$ 100,00 com 10% de comissão, **quando** o pagamento é confirmado, **então** surge no extrato do mês da loja um lançamento `order_payment` com bruto R$ 100,00, comissão R$ 10,00, taxa R$ 0,00 e líquido R$ 90,00, e a soma do extrato bate com os pagamentos do mês.
- **CA-FIN-02**: **Dado** um pedido pago na entrega de R$ 80,00 com 10% de comissão, **quando** o pedido é entregue, **então** surge no extrato um lançamento `on_delivery_debit` com comissão R$ 8,00 e líquido `-R$ 8,00`, somando R$ 8,00 em débitos em aberto; ao quitar o débito no backoffice, o saldo em aberto volta a R$ 0,00 e a auditoria registra a baixa.
- **CA-FIN-03**: **Dado** um pedido pago online de R$ 100,00 com 10% de comissão, **quando** há estorno parcial de R$ 30,00 (R$ 27,00 loja + R$ 3,00 MAWI), **então** surge um lançamento `order_refund` com bruto `-R$ 30,00`, comissão `-R$ 3,00` e líquido `-R$ 27,00`, deixando o resumo do mês com líquido R$ 63,00 e comissão R$ 7,00.
- **CA-FIN-04**: **Dado** o mesmo evento `PaymentConfirmedIntegrationEvent` (ou `RefundCompleted` / `SellerDebitRecorded`) entregue mais de uma vez, **quando** o consumidor processa novamente, **então** nenhuma linha duplicada é criada no extrato.
- **CA-FIN-05** (`RN-FIN-01`): **Dado** um ajuste manual de R$ 30,00 (≤ limite de R$ 50,00) com motivo, **quando** o operador A envia, **então** entra aprovado no extrato e auditado; **dado** um ajuste de R$ 120,00 (> R$ 50,00), **quando** o operador A envia, **então** fica `pending_approval` (não entra no extrato); se o mesmo operador A tenta aprovar, recebe `finance.self_approval_forbidden` (`403`); quando o operador B aprova, o lançamento entra no extrato e é auditado.
- **CA-FIN-06**: **Dado** movimentações no mês `AAAA-MM`, **quando** o dono/financeiro baixa o CSV em `/api/v1/seller/finance/statement.csv?month=AAAA-MM`, **então** recebe `200 text/csv` com BOM UTF-8, todas as linhas do mês, linha de totais correta e sem fórmulas perigosas não escapadas.
- **CA-FIN-07**: **Dado** uma loja com R$ 18,00 de comissão líquida no mês (online + na entrega − estornos), **quando** o operador emite a NFS-e da competência, **então** o `IInvoiceIssuer` simulado emite a nota com valor R$ 18,00, ela aparece para a loja na consulta de NFS-e e uma segunda emissão para o mesmo mês é idempotente; se a comissão líquida do mês for `≤ 0`, recebe `finance.nothing_to_invoice` (`409`).
- **CA-FIN-08**: **Dado** a loja A com movimentações financeiras, **quando** um atendente ou gerente da loja A consulta `/seller/finance/*`, **então** recebe `403`; **quando** o dono da loja B consulta `/seller/finance/*`, **então** nunca vê lançamentos, CSV ou NFS-e da loja A (`SellerIsolationTests`).

## 5. Fora do escopo
- Integração com provedor fiscal real de NFS-e (depende de escolha do provedor e validação contábil `F0-PR-04`; aqui entregamos a interface `IInvoiceIssuer` + `SimulatedInvoiceIssuer`).
- Conciliação com extrato/arquivo externo do PSP real (entra com o ADR-005, Etapa 8).
- Antecipação de recebíveis (F9) e carteira/cashback do consumidor (F6).
- Repasse/saque de entregadores da rede MAWI (F5).
- Cobrança automática via boleto/Pix da fatura de débitos na entrega (F2 registra o débito e permite baixa manual/compensação).

## 6. Plano técnico

### 6.1 Domínio
Schema `finance`, agregados e value objects em `Mawi.Market.Modules.Finance.Domain`:
- `LedgerEntry` (`AggregateRoot<Guid>`, `IOwnedBySeller`): `SellerId`, `OrderId?`, `OrderNumber?`, `Kind` (`OrderPayment` | `OrderRefund` | `OnDeliveryDebit` | `ManualCredit` | `ManualDebit`), `PaymentMethod?`, `SourceKey` (único), `YearMonth` (`AAAA-MM`, fuso América/São Paulo), `GrossCents`, `CommissionCents`, `ProcessingFeeCents`, `DiscountCents`, `NetCents`, `Description`, `OccurredAt`. Imutável após criado.
- `OnDeliveryDebitControl` (`AggregateRoot<Guid>`, `IOwnedBySeller`): controle do débito de comissão de pagamento na entrega (`OrderId`, `OrderNumber`, `SourceDebitId` único, `AmountCents`, `Status`: `Open` | `Settled`, `SettlementReference?`, `SettledBy?`, `SettledAt?`, `RecordedAt`).
- `ManualAdjustment` (`AggregateRoot<Guid>`, `IOwnedBySeller`): `Kind` (`Credit` | `Debit`), `AppliesToCommission` (bool), `AmountCents` (> 0), `Reason` (obrigatório, 5..300 chars), `YearMonth`, `Status` (`PendingApproval` | `Approved` | `Rejected`), `RequiresSecondApproval`, `RequestedBy`, `RequestedAt`, `ReviewedBy?`, `ReviewedAt?`, `ReviewNote?`, `LedgerEntryId?`. Invariante: `ReviewedBy != RequestedBy` quando `RequiresSecondApproval == true`.
- `CommissionInvoice` (`AggregateRoot<Guid>`, `IOwnedBySeller`): `YearMonth` (único por `SellerId`), `CommissionBaseCents` (> 0), `Status` (`Issued` | `Cancelled`), `Provider` (`simulated` etc.), `InvoiceNumber`, `VerificationCode`, `PdfUrl?`, `IssuedBy`, `IssuedAt`.
- `StatementSummary` (value object/cálculo puro): soma de `GrossCents`, `CommissionCents`, `ProcessingFeeCents`, `DiscountCents`, `RefundedGrossCents`, `AdjustmentsNetCents`, `NetCents`, `OnlineNetCents`, `OnDeliveryCommissionCents`, `OpenDebitCents`, `CommissionNetForInvoiceCents`.
- `CsvExporter` (helper puro de domínio/aplicação): gera CSV UTF-8 BOM com `;` e sanitização anti-injection.

### 6.2 Aplicação
- **Consumidores de eventos (Outbox)**:
  - `RecordPaymentOnConfirmedHandler` (`PaymentConfirmedIntegrationEvent`) → cria `LedgerEntry(OrderPayment)` idempotente por `payment:{PaymentId}`.
  - `RecordRefundOnCompletedHandler` (`RefundCompletedIntegrationEvent`) → cria `LedgerEntry(OrderRefund)` idempotente por `refund:{RefundId}`.
  - `RecordDebitOnDeliveryHandler` (`SellerDebitRecordedIntegrationEvent`) → cria `LedgerEntry(OnDeliveryDebit)` + `OnDeliveryDebitControl(Open)` idempotentes por `cod_debit:{DebitId}`.
- **Consultas da loja (dono ou financeiro)**:
  - `GetSellerStatementQuery(YearMonth)` → resumo do mês, débitos em aberto, linhas paginadas/ordenadas do extrato e NFS-e do mês (se emitida).
  - `ExportSellerStatementCsvQuery(YearMonth)` → bytes UTF-8 BOM + nome de arquivo `extrato-mawi-AAAA-MM.csv`.
  - `ListSellerInvoicesQuery()` → histórico de NFS-e da comissão da loja.
- **Comandos e consultas do Backoffice**:
  - `ListAdminAdjustmentsQuery(Status?)` (`finance.read` / `finance.adjust` / `finance.approve`).
  - `RequestManualAdjustmentCommand(SellerId, Kind, AppliesToCommission, AmountCents, Reason, YearMonth)` (`finance.adjust`) — aprova na hora se `AmountCents <= threshold` (criando `LedgerEntry` + `IAuditTrail`), ou deixa `PendingApproval` (`IAuditTrail`).
  - `ReviewManualAdjustmentCommand(AdjustmentId, Approve, Note?)` (`finance.approve`) — recusa autoaprovação (`finance.self_approval_forbidden`), grava `LedgerEntry` se aprovado + `IAuditTrail`.
  - `ListAdminSellerDebitsQuery(SellerId?, OnlyOpen)` (`finance.read`) e `SettleSellerDebitCommand(DebitId, Reference)` (`finance.adjust`) + `IAuditTrail`.
  - `IssueCommissionInvoiceCommand(SellerId, YearMonth)` (`finance.approve`) — calcula comissão líquida do mês, chama `IInvoiceIssuer`, grava `CommissionInvoice` + `IAuditTrail`.
  - `ReconcileMonthQuery(SellerId, YearMonth)` (`finance.read`) — compara totais do livro-razão com `IPaymentsReconciliation` (módulo `payments`).
- **Porta fiscal**: `IInvoiceIssuer` (`IssueAsync(InvoiceIssueRequest, ct)` → `InvoiceIssueResult`), com `SimulatedInvoiceIssuer` registrado quando `Finance:InvoiceProvider == "simulated"` (padrão; qualquer outro valor falha na subida enquanto não houver adaptador real).

### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| GET | `/api/v1/seller/finance/statement?month=AAAA-MM` | dono ou financeiro | finance | — | 200 `SellerStatementDto` |
| GET | `/api/v1/seller/finance/statement.csv?month=AAAA-MM` | dono ou financeiro | finance | — | 200 `text/csv` |
| GET | `/api/v1/seller/finance/invoices` | dono ou financeiro | finance | — | 200 `CommissionInvoiceDto[]` |
| GET | `/api/v1/admin/finance/adjustments` | `finance.read` | finance | — | 200 `ManualAdjustmentDto[]` |
| POST | `/api/v1/admin/finance/adjustments` | `finance.adjust` | finance | **Idempotency-Key** | 201 `ManualAdjustmentDto` |
| POST | `/api/v1/admin/finance/adjustments/{id}/approve` | `finance.approve` | finance | sim | 200 `ManualAdjustmentDto` |
| POST | `/api/v1/admin/finance/adjustments/{id}/reject` | `finance.approve` | finance | sim | 200 `ManualAdjustmentDto` |
| GET | `/api/v1/admin/finance/debits` | `finance.read` | finance | — | 200 `DebitControlDto[]` |
| POST | `/api/v1/admin/finance/debits/{id}/settle` | `finance.adjust` | finance | sim | 200 `DebitControlDto` |
| POST | `/api/v1/admin/finance/invoices/issue` | `finance.approve` | finance | por loja+mês | 200 `CommissionInvoiceDto` |
| GET | `/api/v1/admin/finance/reconciliation?sellerId=&month=` | `finance.read` | finance | — | 200 `ReconciliationDto` |

*(A rota existente `GET /api/v1/seller/payouts` permanece funcionando por compatibilidade.)*

### 6.4 Banco
Schema `finance`:
- `ledger_entries` (`seller_id` com filtro global, `source_key` único, índice `(seller_id, year_month, occurred_at desc)`, índice `(order_id)`).
- `on_delivery_debits` (`seller_id`, `source_debit_id` único, índice `(seller_id, status)`).
- `manual_adjustments` (`seller_id`, índice `(status, requested_at)`).
- `commission_invoices` (`seller_id`, único em `(seller_id, year_month)`).
- Tabelas padrão `outbox_messages` e `outbox_consumers`.
- Migração `InitialFinance` em `Mawi.Market.Modules.Finance.Infrastructure/Persistence/Migrations`.

### 6.5 Integrações e eventos
- **Contratos enriquecidos em `Payments.Contracts`** (sem acoplamento interno):
  - `PaymentConfirmedIntegrationEvent` passa a levar `Method`, `CommissionCents`, `SellerNetCents`, `OrderNumber`, `ConfirmedAt`.
  - `RefundCompletedIntegrationEvent` passa a levar `SellerPartCents`, `CommissionPartCents`, `Reason`, `RefundedAt`.
  - Novo evento `SellerDebitRecordedIntegrationEvent(DebitId, OrderId, StoreId, OrderNumber, OrderTotalCents, CommissionCents, RecordedAt)` publicado ao criar `SellerDebit` em `OrderDeliveredAsync`.
  - Nova interface `IPaymentsReconciliation` em `Payments.Contracts` para consulta de totais mensais por loja (somente leitura) usada na conciliação (`RN-FIN-09`).
- **Backfill/Seed**: na rotina `seed-demo`, a operadora Olívia recebe `finance.read`, `finance.adjust` e `finance.approve`, e uma segunda operadora demo (ex.: conta já existente `11900000002` ou nova operadora financeira) permite testar a aprovação em dupla alçada no Backoffice.

### 6.6 Frontend
- **Portal do Parceiro** (`apps/partner-web`):
  - Nova aba **Financeiro** (visível para `owner` e `finance`, evoluindo a antiga aba "Repasses"): seletor de competência (`AAAA-MM`), cards de resumo (Bruto, Comissão, Estornos/Ajustes, Líquido online, Débitos na entrega em aberto), botão **Baixar CSV**, tabela do extrato pedido a pedido com detalhe de cada coluna e seção **NFS-e da comissão** com número/código e valor do mês. Estados de carregando, vazio e erro.
- **Backoffice** (`apps/backoffice`):
  - Nova aba **Financeiro**: (1) formulário e fila de **Ajustes manuais** com aprovação/rejeição por segundo operador; (2) fila de **Débitos de pagamento na entrega** com botão **Quitar débito** + referência; (3) emissão de **NFS-e da comissão** por loja/mês e botão **Conferir conciliação**.

### 6.7 Segurança e LGPD
- Extrato financeiro não expõe dados pessoais do consumidor (apenas número/ID do pedido e valores).
- Dupla alçada (`RN-FIN-01`) verificada no domínio e no handler comparando `ICurrentUser.UserId` com `RequestedBy`.
- Toda ação administrativa (ajuste, aprovação/rejeição, baixa de débito, emissão de NFS-e) gravada na trilha imutável `IAuditTrail`.
- Proteção contra CSV injection em campos de texto (`Description`, `Reason`).
- Todos os novos endpoints `/seller/finance/*` cobertos automaticamente por `SellerIsolationTests`.

### 6.8 Observabilidade
- Métricas (`Meter` `Mawi.Market.Finance`): lançamentos registrados por tipo, ajustes pendentes de aprovação, divergências de conciliação e NFS-e emitidas.
- Logs estruturados em eventos financeiros, conciliação com divergência (`LogWarning`) e emissão de NFS-e.

## 7. Plano de testes
| CA / RN | Tipo de teste | Nome do teste |
|---|---|---|
| RN-FIN-01 | Unidade | `RN_FIN_01_Ajuste_acima_do_limite_exige_segundo_operador` |
| RN-FIN-04/08 | Unidade | `RN_FIN_04_Resumo_do_extrato_e_RN_FIN_08_Csv_sanitizado` |
| CA-FIN-01..08 | Integração | `CA_FIN_01_...` a `CA_FIN_08_...` + `SellerIsolationTests` |
| Fluxo | E2E | `financeiro.spec.ts` (pedidos online e na entrega → extrato + CSV no Portal → ajuste + NFS-e no Backoffice) |

## 8. Tarefas
- [x] BE enriquecer eventos e adicionar `IPaymentsReconciliation` em `Payments`
- [x] BE módulo `finance` (domínio, aplicação, porta `IInvoiceIssuer` + simulado, infraestrutura, migração `InitialFinance` e API)
- [x] BE testes unitários (`RN-FIN-01/04/08`), testes de integração (`CA-FIN-01..08`), arquitetura e `SellerIsolationTests`
- [x] FE regenerar `api-client`, adicionar textos pt-BR em `packages/i18n`, implementar aba **Financeiro** no Portal do Parceiro e aba **Financeiro** no Backoffice
- [x] QA teste E2E `financeiro.spec.ts` + verificação completa (`dotnet test` + `turbo run lint typecheck test`)

## 9. Decisões aprovadas (2026-12-15)
1. **Valor limite para dupla aprovação em ajuste manual (`RN-FIN-01`)**: **R$ 50,00** (`5000` centavos, configurável via `Finance:DualApprovalThresholdCents`).
2. **Taxa de processamento (`R2`)**: mantida em **R$ 0,00** enquanto no PSP simulado (coluna já modelada e exibida para o PSP real do ADR-005).
3. **NFS-e da comissão (`docs/03 §4` ⚖️)**: implementada atrás da porta `IInvoiceIssuer` com adaptador `SimulatedInvoiceIssuer` até a definição do provedor fiscal e revisão contábil/jurídica (`F0-PR-04`).
4. **Aba no Portal do Parceiro**: aba **Repasses** evoluída para **Financeiro** (mantendo `GET /api/v1/seller/payouts` no ar por compatibilidade).

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial para aprovação | Antigravity |
| 2026-12-15 | 1.0 | Aprovada pelo dono e implementada: módulo `finance`, eventos enriquecidos e `IPaymentsReconciliation` em `payments`, `IInvoiceIssuer` simulado, CSV UTF-8 BOM sanitizado, dupla alçada (`RN-FIN-01`), telas no Portal e Backoffice, 3 unitários + `CA-FIN-01..08` + isolamento + E2E `financeiro.spec.ts` | Antigravity |
