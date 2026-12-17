# SPEC-LOG-002 — Despacho na Rede MAWI: ofertas sequenciais, regras públicas, privacidade e rastreio

Status: **Implementada v1.0** (dono do produto, 2026-12-16)
Módulo: `delivery` + `couriers` + `ordering` + `notifications` + `realtime` (`MarketHub`) · Fase: F5 — Rede MAWI de entregadores (Bloco D — Etapa 25, `F5-BE-02` + `F5-QA-01`) · Autor: Antigravity · Data: 2026-12-16
Specs relacionadas: [docs/33-logistica-entregadores.md](../33-logistica-entregadores.md) (§1–§3, `RN-LOG-01..05`, `CA-LOG-01..03`), [docs/03-regulatorio.md](../03-regulatorio.md) (§5.2 `RN-GAS-02`, §6), [SPEC-DLV-001](SPEC-DLV-001-entrega-propria.md), [SPEC-LOG-001](SPEC-LOG-001-cadastro-entregadores.md)

## 1. Contexto e problema
Hoje o módulo `delivery` (`SPEC-DLV-001`) atende apenas entregas feitas por entregadores próprios da loja. Com o cadastro de entregadores autônomos pronto (`SPEC-LOG-001`), esta etapa adiciona o modo **Rede MAWI**: a loja chama um entregador da rede quando o pedido está quase pronto, o motor seleciona e oferta sequencialmente com regras públicas e transparentes, e o entregador acompanha coleta, rastreio e confirmação segura de entrega.

## 2. Histórias de usuário
- **US-LOG2-01 (Chamar entregador da Rede MAWI)**: como **lojista**, quero solicitar um entregador da Rede MAWI para um pedido aceito/em preparo (exceto pedidos de gás GLP — `RN-GAS-02`) e acompanhar o status do despacho em tempo real.
- **US-LOG2-02 (Oferta transparente antes do aceite — `RN-LOG-01..02`)**: como **entregador online**, quero receber uma oferta em tempo real mostrando **coleta, bairro de destino, distância total e valor a receber** com 30 segundos para aceitar ou recusar — sabendo que recusar nunca gera punição.
- **US-LOG2-03 (Coleta, rastreio e entrega segura — `RN-LOG-03..04`)**: como **entregador**, quero confirmar a coleta pelo código do pedido, enviar minha posição GPS apenas durante a corrida e concluir a entrega com o código de 4 dígitos do cliente (ou foto + suporte após 3 tentativas incorretas — `CA-LOG-03`), sem manter o endereço completo nem o telefone do cliente no meu histórico (`CA-LOG-02`).
- **US-LOG2-04 (Fallback sem entregador — `RN-LOG-05`)**: como **lojista**, se nenhum entregador aceitar em X minutos, quero ser avisado imediatamente para poder assumir com entregador próprio ou cancelar o pedido com estorno integral sem custo para a loja.

## 3. Regras de negócio
- **RN-LOG2-01 (Tabela de frete da cidade e bloqueio GLP)**:
  - Tabela configurável por cidade (`CityNetworkTariff`: taxa base, valor por km, adicional de volume/peso, percentual de repasse ao entregador — padrão **80% entregador / 20% plataforma**).
  - Pedidos contendo categoria de gás GLP **não podem** usar Rede MAWI (`RN-GAS-02`: retorna `422 delivery.glp_own_courier_only`).
- **RN-LOG-01 (Oferta transparente antes do aceite)**:
  - Cada `DispatchOffer` expõe explicitamente ao entregador: `PickupStoreName`, `PickupAddress`, `DestinationDistrict` (somente bairro, nunca endereço completo/telefone antes do aceite), `EstimatedDistanceKm`, `CourierPayoutCents` e `ExpiresAt` (padrão **30 segundos**).
- **RN-LOG-02 (Regra pública de ordenação sem punição por recusa — `CA-LOG-01`)**:
  - Entregadores elegíveis (aprovados, online, na mesma cidade, sem corrida ativa, veículo compatível com o volume) são ordenados por uma fórmula pública e documentada (`GET /api/v1/public/delivery/dispatch-rules`):
    - Peso 50% proximidade até a loja (`distanceKm`),
    - Peso 25% avaliação média (`rating`),
    - Peso 15% taxa de aceite dos últimos 30 dias (`acceptanceRate`),
    - Peso 10% compatibilidade ideal do veículo.
  - Recusar (`decline`) ou deixar expirar **nunca grava penalidade, suspensão nem bloqueio**; apenas avança a fila para o próximo entregador e mantém o entregador elegível nas próximas chamadas (`CA-LOG-01`).
- **RN-LOG-03 (Coleta e entrega com limite de 3 erros — `CA-LOG-03`)**:
  - Após aceitar, o entregador confirma coleta com o número/código do pedido (`POST /api/v1/courier/deliveries/{deliveryId}/pickup`).
  - Na entrega (`POST /api/v1/courier/deliveries/{deliveryId}/complete`), valida o código de 4 dígitos do cliente. Cada erro incrementa `FailedCodeAttempts`. Ao atingir **3 erros**, bloqueia novas tentativas de código (`409 delivery.code_attempts_exceeded`) e exige envio de foto de prova no local + abertura/registro de contato com suporte (`SupportReferenceNote` / foto obrigatória).
- **RN-LOG-04 (Privacidade e rastreio só na corrida — `CA-LOG-02`)**:
  - Posições GPS enviadas fora de uma corrida ativa são rejeitadas (`409`).
  - No histórico de entregas concluídas (`GET /api/v1/courier/deliveries/history`), o DTO devolve apenas `DestinationDistrict`, cidade, valor recebido e horários — **nunca** rua/número/complemento nem telefone do cliente (`CA-LOG-02`).
- **RN-LOG-05 (Sem entregador em X minutos)**:
  - Quando todos os candidatos recusam/expiram ou o prazo total (`NoCourierTimeoutMinutes`, padrão 10 min) estoura, o `DispatchJob` passa para `NoCourierFound` e notifica a loja via SignalR (`store:{sellerId}`).
  - A loja pode escolher: (a) atribuir entregador próprio (`POST /api/v1/seller/orders/{orderId}/fallback-own-courier`) ou (b) cancelar sem penalidade/custo com estorno integral automático ao cliente (`POST /api/v1/seller/orders/{orderId}/cancel-no-courier`).

## 4. Critérios de aceite (viram testes)
- **CA-LOG-01 (Recusa sem punição e próximo da fila)**: **Dado** 2 entregadores online A (mais próximo) e B, **quando** A recebe a oferta (vendo coleta, bairro, distância e valor) e recusa, **então** B recebe a oferta em seguida, nenhuma penalidade é gravada para A e A continua elegível na próxima corrida.
- **CA-LOG-02 (Privacidade pós-entrega — `RN-LOG-04`)**: **Dado** uma entrega da rede concluída, **quando** o entregador consulta seu histórico, **então** vê o bairro de destino e o ganho, mas nunca o endereço completo nem o telefone do cliente.
- **CA-LOG-03 (3 erros de código exigem foto e suporte — `RN-LOG-03`)**: **Dado** uma corrida em andamento, **quando** o entregador informa o código incorreto 3 vezes, **então** a 3ª falha retorna `delivery.code_attempts_exceeded` e a entrega só conclui com foto de prova + registro de contato com o suporte.
- **CA-LOG-04 (Sem entregador -> fallback loja ou estorno sem custo — `RN-LOG-05`)**: **Dado** um despacho sem entregador disponível ou após expiração, **então** o job vai para `no_courier_found` e a loja pode cancelar sem custo (com estorno ao cliente) ou atribuir entregador próprio.
- **CA-LOG-05 (Isolamento e GLP)**: entregador A não aceita nem recusa oferta destinada a B (`404`); pedido de gás GLP é bloqueado no despacho da rede (`422`).

## 5. Desenho técnico
- Estende `Delivery` (`DeliveryDbContext`, migração `AddMawiNetworkDispatch`): entidades `DispatchJob`, `DispatchOffer`, `CityNetworkTariff`, colunas `Mode` (`OwnStore | MawiNetwork`), `CourierPayoutCents`, `PlatformMarginCents`, `FailedCodeAttempts`, `PickedUpAt`, `SupportContactNote` em `Delivery`.
- `Realtime`: grupo `courier:{accountId}` autorizado em `MarketHub` (`JoinCourier` / `LeaveCourier`, somente o próprio usuário autenticado) + eventos `courier.offer_received`, `courier.offer_expired`, `dispatch.no_courier_found`.
- Evento de integração emitido ao concluir corrida da rede: `NetworkDeliveryCompletedIntegrationEvent(DeliveryId, OrderId, StoreId, CourierAccountId, DeliveryFeeCents, CourierPayoutCents, PlatformMarginCents, DurationSeconds, CompletedAt)` — consumido por `Couriers` (`SPEC-LOG-003`) para crédito na carteira!
- Endpoints:
  - Público: `GET /api/v1/public/delivery/dispatch-rules` (transparência dos pesos da fila).
  - Loja: `POST /api/v1/seller/orders/{orderId}/dispatch-network`, `POST /api/v1/seller/orders/{orderId}/cancel-no-courier`, `POST /api/v1/seller/orders/{orderId}/fallback-own-courier`.
  - Entregador: `GET /api/v1/courier/offers/current`, `POST /api/v1/courier/offers/{offerId}/accept`, `POST /api/v1/courier/offers/{offerId}/decline`, `POST /api/v1/courier/deliveries/{deliveryId}/pickup`, `POST /api/v1/courier/deliveries/{deliveryId}/complete-with-support`, `GET /api/v1/courier/deliveries/history`.
  - Backoffice (`delivery.manage` / `couriers.manage`): `POST /api/v1/admin/delivery/process-dispatch-timeouts`.

## 6. Plano de testes
- Unidade (`Delivery.UnitTests`): algoritmo de score público, transições de oferta/job, bloqueio após 3 erros de código.
- Integração (`NetworkDispatchTests`): `CA_LOG_01..05` + SignalR `courier:{accountId}` + `ArchitectureTests`.
- E2E (`e2e/tests/fluxo-08-rede-entregadores.spec.ts`): **Fluxo 8** (oferta → recusa → aceite pelo próximo → coleta → rastreio → entrega com código → histórico anonimizado).
- Carga: executar `e2e/load/tracking-load.mjs` (300 entregadores a cada 5 s).

## 7. Tarefas
- [x] BE estender `Delivery`, `Realtime`/`MarketHub`, migração `AddMawiNetworkDispatch` e integração com `Couriers`/`Ordering`/`Payments`
- [x] BE `Delivery.UnitTests`, `NetworkDispatchTests` (`CA_LOG_01..05`) e `ArchitectureTests`
- [x] FE regenerar `@mawi-market/api-client` e adicionar botão "Chamar Rede MAWI" + fallback no Portal do Parceiro (`apps/partner-web`)
- [x] QA criar o E2E Fluxo 8 (`fluxo-08-rede-entregadores.spec.ts`) e a carga de rastreio (`tracking-load.mjs`). A execução integrada requer Docker/ PostgreSQL.

## 8. Decisões em aberto (para aprovação do dono do produto)
1. **Tempo de aceite por oferta**: **30 segundos** por entregador, com timeout global de **10 minutos** para acionar `NoCourierFound` (`RN-LOG-05`). *(Recomendação: sim, parametrizável em `DeliveryOptions`.)*
2. **Split padrão da taxa na Rede MAWI**: **80% entregador / 20% plataforma MAWI** (parametrizável por cidade na `CityNetworkTariff`). *(Recomendação: sim.)*

## 9. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-16 | 0.1 | Proposta inicial do despacho na Rede MAWI (`F5-BE-02` + `F5-QA-01`, Etapa 25) | Antigravity |
| 2026-12-16 | 1.0 | Despacho, rastreio, fallback, app e testes implementados | Codex |
