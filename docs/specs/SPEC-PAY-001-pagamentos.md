# SPEC-PAY-001 — Pagamentos do pedido: Pix, cartão, na entrega, split e estorno

Status: Aprovada (dono do produto, 2026-12-15) · Implementada (v1.1)
Módulo: `payments` · Fase: F2 (F2-BE-02, F2-BE-07 parcial) · Autor: Claude · Data: 2026-12-15
Specs relacionadas: [docs/20 §4](../20-nucleo.md), [docs/03](../03-regulatorio.md), [ADR-005](../adr/ADR-005-psp-marketplace.md), [SPEC-ORD-001](SPEC-ORD-001-pedido-delivery.md)

## 1. Contexto e problema
O pedido precisa ser pago sem que o dinheiro passe pela conta do MAWI: o PSP faz o **split** entre loja (subconta) e comissão do MAWI. A escolha do PSP está **pendente** (ADR-005, F0-PR-05). Para não travar a F2, o módulo nasce com uma **porta** (`IPaymentGateway`) e um adaptador **simulado** para desenvolvimento e testes; o adaptador real entra quando o ADR-005 for decidido. "Pagamento na entrega" (dinheiro/maquininha da loja) não depende do PSP e pode ir ao piloto antes.

## 2. Histórias de usuário
- Como **consumidor**, quero pagar com Pix (QR/copia e cola) ou cartão salvo, ou pagar na entrega quando a loja aceitar.
- Como **dono**, quero receber o líquido de cada pedido na minha subconta e ver a comissão descontada.
- Como **operador**, quero estornar um item ou o pedido inteiro, com o split revertido proporcionalmente.

## 3. Regras de negócio
- RN-PAY-01: Confirmação só por **webhook verificado + consulta ao PSP**; nunca pelo retorno do app (docs/20).
- RN-PAY-02: Webhook repetido não duplica efeito (idempotência pelo id do evento do PSP).
- RN-PAY-03: Estorno parcial por item; split revertido proporcionalmente (comissão incluída).
- RN-PAY-04: Pedido pago na entrega não tem split: a comissão vira **débito da loja** (descontado do próximo repasse ou faturado).
- RN-PAY-05: Pix expira em 15 min sem pagamento → pedido `cancelado` antes de chegar à loja.
- RN-PAY-06: Cartão só tokenizado pelo PSP (nenhum dado de cartão no MAWI — fora do escopo PCI).
- RN-PAY-07: Loja sem subconta aprovada no PSP só aceita pagamento na entrega (liga RN-SEL-07).
- RN-PAY-08: Comissão por loja/categoria em basis points, gravada no pedido no momento da compra.

## 4. Critérios de aceite
- CA-PAY-01 (docs/20, adaptado à Entrega): **Dado** um pedido pago por Pix, **quando** o PSP confirma, **então** o pedido vai para `aguardando_aceite` e o split credita a loja com o líquido e o MAWI com a comissão.
- CA-PAY-02: **Dado** o mesmo webhook recebido 3 vezes, **então** o pedido é confirmado uma única vez.
- CA-PAY-03: **Dado** um pedido de R$ 100 com 10% de comissão, **quando** um item de R$ 30 é estornado, **então** o PSP recebe estorno de R$ 30 com R$ 27 da loja e R$ 3 do MAWI.
- CA-PAY-04: **Dado** um pedido pago na entrega de R$ 80 com 10% de comissão, **quando** é entregue, **então** nasce um débito de R$ 8 para a loja.
- CA-PAY-05: **Dado** um webhook com assinatura inválida, **então** é recusado (401) e nada muda.

## 5. Fora do escopo
- Carteira MAWI e cashback — F6.
- Custódia do Desapega (pagamento protegido) — F4.
- Pré-autorização por peso (mercado) — sub-vertical posterior.
- NFS-e da comissão e relatório mensal — F2-BE-07 (`finance`), spec própria.

## 6. Plano técnico
### 6.1 Domínio
`Payment` (raiz): pedido, método, valor, split (loja, comissão), estado (`pendente → autorizado → capturado → estornado parcial/total`, `falhou`, `expirado`), eventos do PSP recebidos (id, tipo). `Refund` (por item ou total). `SellerDebit` (pagamento na entrega). Eventos `PaymentConfirmed`, `PaymentFailed`, `RefundCompleted`.
### 6.2 Aplicação
`StartPayment(orderId, method)`, `HandleWebhook(provider, payload, signature)`, `RequestRefund(orderId, lines|total, reason)`, `RecordCashOnDelivery`. Porta `IPaymentGateway`: `CreatePix`, `ChargeCard(token)`, `Refund`, `GetStatus`, `VerifySignature`. Adaptadores: `SimulatedGateway` (dev/testes, com painel para "pagar" o Pix) e o real do ADR-005.
### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| POST | `/api/v1/me/orders/{id}/payment` | consumidor | payments | **Idempotency-Key** | 201 (Pix: QR e copia e cola) |
| GET | `/api/v1/me/orders/{id}/payment` | consumidor | payments | — | 200 |
| POST | `/api/v1/webhooks/payments/{provider}` | assinatura do PSP | payments | por id do evento | 200/401 |
| POST | `/api/v1/admin/orders/{id}/refunds` | `payments.refund` | payments | sim | 202 |
| GET | `/api/v1/seller/payouts` | dono | payments | — | 200 |
### 6.4 Banco
Schema `payments`: `payments` (`seller_id`, `customer_id`, `order_id` único), `payment_events` (id do PSP único), `refunds`, `seller_debits`. Valores em centavos.
### 6.5 Integrações e eventos
PSP (ADR-005). Consome `OrderPlaced`, `OrderExpired`, `OrderRejected`, `OrderCancelled`, itens removidos (RN-DLV-06). Publica `PaymentConfirmed`/`RefundCompleted` para o `ordering`.
### 6.6 Frontend
App/site: escolha do método, tela do Pix (QR, copiar, contagem de 15 min), cartão via componente do PSP. Portal: repasses e débitos. Backoffice: estorno com motivo.
### 6.7 Segurança e LGPD
Sem PAN/CVV no MAWI. Segredos do webhook no cofre (F0-OP). Todo estorno manual auditado (SPEC-AUD-001). Webhook só HTTPS, assinatura e consulta de confirmação.
### 6.8 Observabilidade
Taxa de aprovação por método, tempo de confirmação do Pix, webhooks recusados, divergência entre PSP e MAWI (conciliação diária).

## 7. Plano de testes
| CA | Tipo de teste | Nome do teste |
|---|---|---|
| CA-PAY-01..05 | Integração com o `SimulatedGateway` | `CA_PAY_0x_...` |
| Adaptador real | Contrato contra o sandbox do PSP (noturno, F2-QA-01) | `Psp_sandbox_...` |

## 8. Tarefas
- [x] BE módulo `payments` com porta e adaptador simulado; pagamento na entrega
- [ ] BE adaptador do PSP escolhido (depois do ADR-005)
- [x] FE checkout de pagamento (App/site), repasses (Portal), estorno (Backoffice)
- [x] QA testes da seção 7

## 9. Pontos em aberto (para o dono)
1. **ADR-005**: qual PSP? (bloqueia o adaptador real e a subconta das lojas).
2. Comissão de lançamento na cidade piloto (F0-PR, precificação).
3. Pagamento na entrega já no primeiro dia do piloto (sem PSP) ou só junto com o Pix?

### 9.1 Notas da implementação (v1.1)
- Módulo `payments` (schema `payments`: `payments` com estornos em jsonb, `seller_debits`, `processed_webhooks`). Porta `IPaymentGateway`; **só o adaptador simulado existe** até o ADR-005 (outro valor em `Payments:Provider` impede a API de subir).
- PSP simulado: Pix com código "copia e cola" e vencimento de 15 min; cartão por token (`tok_approved` aprova, `tok_declined` recusa); webhook assinado com HMAC-SHA256 no cabeçalho `X-Mawi-Signature`; rota só de desenvolvimento `POST /dev/payments/{id}/pay` (não existe em produção) para "pagar" o Pix.
- Cartão: confirmado pela resposta síncrona do PSP seguida de consulta (RN-PAY-01); **cartão recusado não cancela o pedido**, que segue aguardando pagamento até o prazo.
- Webhook: assinatura → deduplicação por id do evento (chave primária) → consulta ao PSP → efeito. Pix pago depois do cancelamento é estornado inteiro.
- Comissão de 10% (`Payments:CommissionBps`) até a precificação (F0-PR); toda loja aprovada "recebe pelo app" no simulado (com o PSP real exigirá subconta, RN-PAY-07).
- Pagamento na entrega gera `seller_debit` da comissão quando o pedido é entregue. Repasses em `GET /seller/payouts` (dono e financeiro). Estorno manual em `POST /admin/orders/{id}/refunds` (`payments.refund`, auditado).

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial para a F2 (com adaptador simulado enquanto o ADR-005 não é decidido) | Claude |
| 2026-12-15 | 1.0 | Aprovada pelo dono do produto ("pode fazer tudo"); pontos em aberto seguem o proposto: PSP simulado até o ADR-005; pagamento na entrega disponível desde já; comissão padrão de 10% (parâmetro) até a precificação | Dono do produto |
| 2026-12-15 | 1.1 | Implementada (backend, telas e testes); divergências e decisões em §9.1 | Claude |
