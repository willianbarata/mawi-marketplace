# SPEC-ORD-001 — Carrinho, checkout e pedido de delivery

Status: Aprovada (dono do produto, 2026-12-15) · Implementada (v1.1)
Módulo: `ordering` · Fase: F2 (F2-BE-01, F2-APP-01, F2-APP-02) · Autor: Claude · Data: 2026-12-15
Specs relacionadas: [docs/32 §3](../32-delivery.md), [SPEC-CAT-001](SPEC-CAT-001-catalogo.md), [SPEC-GEO-001](SPEC-GEO-001-cidades-enderecos-areas.md), [SPEC-PAY-001](SPEC-PAY-001-pagamentos.md), [SPEC-DLV-001](SPEC-DLV-001-entrega-propria.md), [SPEC-SEL-002](SPEC-SEL-002-horario-e-pausa-da-loja.md)

## 1. Contexto e problema
Com o cardápio no ar (F1), falta o consumidor **comprar**: montar o carrinho com complementos, escolher endereço e pagamento, e a loja receber, aceitar e preparar o pedido em tempo real. É o coração do M1 (4 semanas de pedidos reais na cidade piloto). Atores: consumidor (App MAWI/site), equipe da loja (MAWI Parceiro/Portal), operador (suporte).

## 2. Histórias de usuário
- Como **consumidor**, quero montar o pedido com tamanhos, complementos e observação, ver taxa e tempo de entrega e pagar, para receber em casa.
- Como **atendente**, quero ouvir o pedido novo e aceitar ou recusar com motivo, para não perder venda.
- Como **cozinha**, quero ver os pedidos aceitos e marcar "pronto".
- Como **consumidor**, quero acompanhar o status e cancelar enquanto a loja não aceitou.
- Como **dono**, quero que pedidos não aceitos em 8 min sejam cancelados e estornados automaticamente.

## 3. Regras de negócio
- RN-ORD-01: Carrinho de **uma loja** por vez na Entrega (multi-loja é Lojas, F3). Trocar de loja pede confirmação e esvazia o carrinho.
- RN-ORD-02: O servidor **recalcula tudo** no checkout com o `PriceCalculator` (SPEC-CAT-001): disponibilidade, complementos (RN-DLV-05), meio a meio; o preço do app nunca vale. O pedido guarda a **cópia** de nome, preço, complementos e atributos de cada item (RN-CAT-06).
- RN-ORD-03: Endereço do consumidor dentro de uma faixa da área de entrega da loja; taxa e tempo vêm da cotação (SPEC-GEO-001, faixa mais barata). Pedido mínimo da loja respeitado.
- RN-ORD-04: Só loja **aberta** recebe pedido (SPEC-SEL-002); item fora do horário ou esgotado é recusado com o motivo.
- RN-ORD-05: Estados: `aguardando_pagamento → aguardando_aceite → aceito → em_preparo → pronto → saiu_para_entrega → entregue`; ramos `recusado`, `expirado`, `cancelado`. Cada transição tem quem pode fazê-la e fica no histórico do pedido (quem, quando).
- RN-ORD-06: RN-DLV-01: 8 min para aceitar (parâmetro por cidade); sem aceite → `expirado`, estorno (SPEC-PAY-001) e aviso. Após N expirações no dia (parâmetro), a loja é pausada (SPEC-SEL-002).
- RN-ORD-07: RN-DLV-03: o consumidor cancela sem custo até o aceite; depois, só com aprovação da loja ou por atraso acima do prometido.
- RN-ORD-08: RN-DLV-06: item que acabou depois do pedido → a loja propõe substituição ou remoção; o consumidor responde em até 5 min; sem resposta, vale a remoção com estorno parcial.
- RN-ORD-09: Pedido com item de categoria 18+ exige que a conta tenha declarado 18+ e gera código de entrega (RN-DLV-07/08) — bebidas só na F7, mas a regra já vale para qualquer categoria com idade mínima.
- RN-ORD-10: Número do pedido curto e legível por loja e dia (ex.: #0042) para a conversa loja–cliente.
- RN-ORD-11: Checkout idempotente (`Idempotency-Key`): repetir o envio não cria dois pedidos.

## 4. Critérios de aceite
- CA-ORD-01 (= CA-DLV-02): **Dado** uma pizza que aceita 2 sabores, **quando** o checkout traz 3, **então** a API recusa com `catalog.flavors_invalid` e nada é cobrado.
- CA-ORD-02: **Dado** um item cujo preço mudou depois de ir para o carrinho, **quando** o checkout é enviado, **então** o pedido usa o preço atual e o app mostra o total novo antes de pagar.
- CA-ORD-03 (= CA-DLV-01): **Dado** um pedido pago, **quando** a loja não aceita em 8 min, **então** ele vira `expirado`, o estorno é pedido ao PSP e o consumidor é avisado.
- CA-ORD-04: **Dado** um endereço fora de todas as faixas da loja, **quando** o consumidor fecha o pedido, **então** recebe `geo.out_of_area`.
- CA-ORD-05: **Dado** um pedido `aceito`, **quando** o consumidor tenta cancelar, **então** recebe `ordering.cancel_requires_store`.
- CA-ORD-06: **Dado** o mesmo checkout enviado duas vezes com a mesma `Idempotency-Key`, **então** existe um único pedido.
- CA-ORD-07: **Dado** um pedido de outra loja, **quando** um membro da loja A tenta aceitá-lo, **então** recebe 403 (suíte de isolamento).

## 5. Fora do escopo
- Carrinho com várias lojas, prazos de aceite de varejo e devolução — F3.
- Itens por peso e substituição de mercado (RN-GRC) — sub-vertical posterior.
- Farmácia (receita) — F7.
- Cupom automático por atraso (RN-DLV-04) — com o `promotions` (F6); na F2 só registra o atraso.
- Gorjeta, agendamento de pedido, retirada no balcão — pós-M1.

## 6. Plano técnico
### 6.1 Domínio
`Cart` (raiz, do consumidor): loja, linhas (`ItemId`, tamanho, opções, segundo sabor, quantidade, observação). `Order` (raiz, `IOwnedBySeller` + `customer_id`): número, cópia das linhas e preços, endereço (cópia), taxa, tempo prometido, forma de pagamento, estado e histórico, prazo de aceite. Eventos `OrderPlaced`, `OrderAccepted`, `OrderRejected`, `OrderExpired`, `OrderReady`, `OrderCancelled`, `OrderDelivered`.
### 6.2 Aplicação
Consumidor: `GetCart`, `PutCartLine`, `RemoveCartLine`, `QuoteCheckout` (total, taxa, tempo, avisos), `PlaceOrder`, `CancelOrder`, `AnswerSubstitution`, `GetMyOrders`, `GetOrder`. Loja: `ListOrders(status)`, `Accept(prepMinutes)`, `Reject(reason)`, `MarkPreparing`, `MarkReady`, `ProposeSubstitution`. Rotina: `ExpireUnaccepted` (a cada minuto).
### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| GET/PUT/DELETE | `/api/v1/me/cart` (+ `/lines/{id}`) | consumidor | ordering | PUT sim | 200/204 |
| POST | `/api/v1/me/checkout/quote` | consumidor | ordering | sim | 200 |
| POST | `/api/v1/me/orders` | consumidor | ordering | **Idempotency-Key** | 201 |
| GET | `/api/v1/me/orders` \| `/{id}` | consumidor | ordering | — | 200 |
| POST | `/api/v1/me/orders/{id}/cancel` \| `/substitution` | consumidor | ordering | sim | 204 |
| GET | `/api/v1/seller/orders?status=` | membro da loja | ordering | — | 200 |
| POST | `/api/v1/seller/orders/{id}/accept` \| `reject` \| `preparing` \| `ready` \| `substitution` | membro (papéis por ação) | ordering | sim | 204 |
### 6.4 Banco
Schema `ordering`: `carts`, `cart_lines`, `orders` (`seller_id`, `customer_id`, número por loja/dia único), `order_lines` (cópia jsonb das opções), `order_events` (histórico). Índices por (`seller_id`, `status`, `created_at`) e (`customer_id`, `created_at`).
### 6.5 Integrações e eventos
Consome: `catalog` (preço e disponibilidade, via contrato `IMenuPricing`), `geo` (`IDeliveryQuotes`), `sellers` (status da loja), `payments` (`PaymentConfirmed`, `RefundCompleted`). Publica eventos para `payments` (estorno), `delivery` (pedido pronto), tempo real (F2-BE-05) e notificações.
### 6.6 Frontend
App MAWI/site: botão "Adicionar" no cardápio com folha de complementos, carrinho, checkout (endereço, pagamento, resumo), acompanhamento. MAWI Parceiro: fila de pedidos com som contínuo (RN-DLV-02), aceitar com tempo de preparo, recusar com motivo, pronto. Portal: lista e detalhe de pedidos.
### 6.7 Segurança e LGPD
Endereço e telefone do consumidor visíveis para a loja só enquanto o pedido está ativo + 24 h (depois, mascarados). Isolamento entre lojas (suíte automática) e entre consumidores (consumidor só vê os próprios pedidos — suíte nova, mesmo padrão).
### 6.8 Observabilidade
Tempo até o aceite (p50/p95 por loja), taxa de expiração, cancelamentos por motivo, pedidos por hora; alerta se a expiração passar de 10% numa hora.

## 7. Plano de testes
| CA | Tipo de teste | Nome do teste |
|---|---|---|
| CA-ORD-01, 02 | Unidade + integração | `CA_ORD_0x_...` |
| CA-ORD-03 | Integração (relógio fixo) | `CA_ORD_03_...` |
| CA-ORD-04..06 | Integração | `CA_ORD_0x_...` |
| CA-ORD-07 | Suíte de isolamento | automática |
| Fluxo pedir → aceitar → pronto | E2E (fluxo 3 de docs/60) | `pedido-delivery` |

## 8. Tarefas
- [x] BE módulo `ordering` (carrinho, checkout, pedido, rotina de expiração)
- [x] BE contrato de preço no `catalog` (`IMenuPricing`) usando o `PriceCalculator`
- [x] FE App/site: carrinho e checkout; acompanhamento
- [x] FE MAWI Parceiro: fila de pedidos com som; Portal: pedidos
- [x] QA testes da seção 7 + suíte de isolamento de consumidores

## 9. Pontos em aberto (para o dono)
1. Prazo de aceite: 8 min para todos ou por sub-vertical (gás pode precisar de mais)?
2. N de expirações no dia para pausar a loja automaticamente (proposta: 3).
3. Pedido mínimo: por loja (proposta) ou também por cidade?

### 9.1 Notas da implementação (v1.1)
- Módulo `ordering` (schema `ordering`: `carts`, `orders` com linhas/endereço/histórico em jsonb, `store_settings`). Preço sempre recalculado pelo `IMenuPricing` do catálogo (RN-ORD-02); `PriceChanged` avisa o cliente (CA-ORD-02).
- **Integração síncrona por contratos** em vez de eventos entre módulos: pagamentos chama `IOrderPayments`, entrega chama `IOrderDeliveries`, o pedido chama `IOrderSettlement` (estorno e débito). Os eventos de integração continuam publicados no outbox para quem vier depois (notificação, BI).
- **Tempo real por polling** (fila da loja a cada 10 s com bipe; acompanhamento do cliente a cada 5 s). SignalR + push ficam com a F2-BE-05, que ainda não tem spec.
- Expiração (8 min), pausa automática (3 expirações no dia → 30 min), troca sem resposta e pedido não pago (20 min) rodam no `OrderTimeoutsJob` a cada 30 s (`ProcessOrderTimeoutsCommand`).
- O código de entrega fica no pedido em texto e só aparece para o cliente (a loja e o entregador veem apenas "entrega com código"); o hash fica para quando houver dado sensível junto.
- **Número do pedido** (v1.2): o teste de carga mostrou número repetido com pedidos simultâneos; agora vem de `ordering.order_counters` num só comando (`INSERT … ON CONFLICT … RETURNING`). Teste `Pedidos_simultaneos_na_mesma_loja_nao_repetem_numero`.
- Testes: CA-ORD-01..07 e RN-ORD-01/04/05/06/09 em `OrderingTests` (integração). CA-ORD-07 também na suíte de isolamento (descobre as rotas `/seller/*` sozinha).

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial para a F2 | Claude |
| 2026-12-15 | 1.0 | Aprovada pelo dono do produto ("pode fazer tudo"); pontos em aberto seguem o proposto: 8 min para todas as sub-verticais; 3 expirações no dia pausam a loja por 30 min; pedido mínimo por loja | Dono do produto |
| 2026-12-15 | 1.1 | Implementada (backend, telas e testes); divergências e decisões em §9.1 | Claude |
| 2026-12-15 | 1.2 | Número do pedido atômico (achado do teste de carga) | Claude |
