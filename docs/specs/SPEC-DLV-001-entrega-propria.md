# SPEC-DLV-001 — Entrega pela própria loja: entregador, rastreio, código e troca de vasilhame

Status: Aprovada (dono do produto, 2026-12-15) · Implementada (v1.1)
Módulo: `delivery` · Fase: F2 (F2-BE-03, F2-BE-04, F2-APP-03) · Autor: Claude · Data: 2026-12-15
Specs relacionadas: [docs/32](../32-delivery.md), [docs/33](../33-logistica-entregadores.md), [docs/03 §5.2](../03-regulatorio.md), [SPEC-ORD-001](SPEC-ORD-001-pedido-delivery.md), [SPEC-GEO-001](SPEC-GEO-001-cidades-enderecos-areas.md)

## 1. Contexto e problema
No M1, quem entrega é o **entregador da própria loja** (a rede MAWI de entregadores é a F5). A loja precisa despachar o pedido para um entregador seu, o consumidor quer ver no mapa onde ele está, e a entrega precisa de prova (código). Água e gás têm regras próprias: só o entregador da revenda leva GLP e a troca do vasilhame é confirmada na porta.

## 2. Histórias de usuário
- Como **dono**, quero cadastrar meus entregadores (convite por telefone) e atribuir o pedido pronto a um deles.
- Como **entregador da loja**, quero ver os pedidos atribuídos, navegar até o endereço e confirmar a entrega com o código do cliente.
- Como **consumidor**, quero ver o entregador no mapa e receber o código de entrega.
- Como **revenda de gás**, quero que o entregador confirme a troca do vasilhame (ou a venda do vasilhame) na entrega.
- Como **consumidor de gás**, quero recomprar em um toque e receber lembrete quando estiver na hora.

## 3. Regras de negócio
- RN-DLV1-01: Entregador da loja = membro da equipe com papel `courier` (SPEC-SEL-001 ganha o papel); entra pelo MAWI Entregador com o mesmo login por telefone.
- RN-DLV1-02: Pedido `pronto` → loja atribui o entregador → `saiu_para_entrega`. A loja pode trocar o entregador antes da saída.
- RN-DLV1-03: Posição do entregador enviada a cada 10 s enquanto há entrega em andamento e só durante ela (LGPD); guardada 30 dias para disputa e apagada depois.
- RN-DLV1-04 (RN-DLV-07): Código de 4 dígitos para pedidos acima de um valor (parâmetro por cidade) e sempre em categoria com idade mínima. Sem o código, a entrega só é concluída com foto + justificativa, e vira caso de suporte.
- RN-DLV1-05 (RN-GAS-02): Item com atributo `troca = true` exige que o entregador marque "vasilhame recebido" ou "cliente sem vasilhame" (vende o vasilhame se a loja oferecer, com cobrança na entrega).
- RN-DLV1-06 (RN-GAS-03): Categoria Gás de cozinha só é entregue por entregador da revenda (nunca pela rede MAWI, mesmo depois da F5).
- RN-DLV1-07 (RN-GAS-04): Lembrete de recompra = data do último pedido + intervalo médio do cliente (mínimo de 2 pedidos); "pedir de novo" recria o carrinho com os preços atuais.
- RN-DLV1-08 (RN-DLV-08): Item 18+ sem documento na entrega → o item volta, é estornado e a entrega é concluída sem ele (taxa não reembolsada).

## 4. Critérios de aceite
- CA-DLV1-01: **Dado** um pedido pronto atribuído ao entregador da loja, **quando** ele informa o código certo, **então** o pedido vira `entregue`.
- CA-DLV1-02: **Dado** um código errado 5 vezes, **então** a confirmação por código é bloqueada e o pedido vai para o suporte.
- CA-DLV1-03: **Dado** um pedido com "Gás P13 (troca)", **quando** o entregador conclui sem marcar o vasilhame, **então** recebe `delivery.cylinder_exchange_required`.
- CA-DLV1-04 (= CA-DLV-03): **Dado** um pedido com item 18+, **quando** o entregador marca "sem documento", **então** o item é estornado e o pedido é concluído sem ele.
- CA-DLV1-05: **Dado** um entregador de outra loja, **quando** tenta ver ou concluir o pedido, **então** recebe 403.
- CA-DLV1-06: **Dado** uma entrega concluída, **quando** o consumidor abre o rastreio, **então** a posição do entregador não é mais enviada.

## 5. Fora do escopo
- Rede MAWI de entregadores, ofertas e ganhos — F5.
- Cotação por rota real (hoje é por faixa de área, SPEC-GEO-001) — adaptador de rotas com o ADR-004.
- Retirada no balcão — pós-M1.

## 6. Plano técnico
### 6.1 Domínio
`Delivery` (raiz, `IOwnedBySeller`): pedido, entregador, código (hash), tentativas, estado (`atribuída → a_caminho → entregue | falhou`), confirmações (vasilhame, documento), fotos de prova. `CourierPosition` (série temporal, 30 dias). `RepurchaseReminder` (do consumidor).
### 6.2 Aplicação
Loja: `AssignCourier`, `ReassignCourier`. Entregador: `ListMyDeliveries`, `StartDelivery`, `PushPosition`, `ConfirmWithCode`, `ConfirmWithoutCode(photo, reason)`, `ConfirmCylinder(received|sold)`, `RejectAgeRestrictedItem`. Consumidor: `TrackOrder`, `Reorder`. Rotina: lembretes de recompra.
### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| POST | `/api/v1/seller/orders/{id}/courier` | dono/gerente/atendente | delivery | sim | 204 |
| GET | `/api/v1/courier/deliveries` | entregador (membro `courier`) | delivery | — | 200 |
| POST | `/api/v1/courier/deliveries/{id}/start` \| `position` \| `confirm` \| `cylinder` \| `age-check` | entregador atribuído | delivery | sim | 204 |
| GET | `/api/v1/me/orders/{id}/tracking` | consumidor dono do pedido | delivery | — | 200 (+ SignalR) |
| POST | `/api/v1/me/orders/{id}/reorder` | consumidor | ordering | sim | 201 |
### 6.4 Banco
Schema `delivery`: `deliveries` (`seller_id`, `order_id` único, `courier_account_id`), `courier_positions` (particionada por dia, `geography(Point)`, apagada após 30 dias), `delivery_proofs`. Schema `ordering`: `repurchase_reminders`.
### 6.5 Integrações e eventos
Consome `OrderReady` e `OrderCancelled`; publica `DeliveryStarted`, `DeliveryCompleted`, `ItemReturned` (para estorno). Tempo real via SignalR (F2-BE-05) e push.
### 6.6 Frontend
MAWI Entregador (modo loja): lista de entregas, botão de navegação (abre o app de mapas do aparelho), código, vasilhame, documento. MAWI Parceiro: atribuir entregador. App MAWI: mapa do rastreio com o pino do entregador e o código em destaque; "Pedir de novo".
### 6.7 Segurança e LGPD
Posição só durante a entrega; consumidor vê só a do próprio pedido; retenção de 30 dias. Código guardado como hash. Fotos de prova visíveis à loja e ao suporte por 90 dias.
### 6.8 Observabilidade
Tempo de entrega (saída → entregue) por loja, entregas sem código, falhas de GPS, posições por minuto.

## 7. Plano de testes
| CA | Tipo de teste | Nome do teste |
|---|---|---|
| CA-DLV1-01..05 | Integração | `CA_DLV1_0x_...` |
| CA-DLV1-06 | Integração (SignalR) | `CA_DLV1_06_...` |
| Fluxo do entregador | E2E (fluxo 4 de docs/60) | `entrega-propria` |

## 8. Tarefas
- [x] BE papel `courier` na equipe (SPEC-SEL-001 v1.4) e módulo `delivery`
- [x] BE rastreio em tempo real e retenção de posições
- [x] FE MAWI Entregador (modo loja); atribuição no MAWI Parceiro; rastreio no App MAWI
- [x] QA testes da seção 7

## 9. Pontos em aberto (para o dono)
1. Valor mínimo do pedido para exigir código (proposta: R$ 100) e se gás sempre exige.
2. Vender vasilhame na entrega: preço cadastrado pela loja como item "Vasilhame P13"?
3. Lembrete de recompra por push e WhatsApp, ou só push no piloto?

### 9.1 Notas da implementação (v1.1)
- Módulo `delivery` (schema `delivery`: `deliveries`, `courier_positions`). O `{id}` das rotas `/courier/deliveries/{id}/...` é o id da entrega; as ações devolvem 200 com a entrega (não 204), e a atribuição devolve 200 com a entrega.
- Rotas a mais: `GET /seller/couriers` (para escolher) e `GET /seller/orders/{id}/delivery` (quem está levando).
- Entregador de outra loja, ou não atribuído, recebe 403 `delivery.not_yours` (CA-DLV1-05).
- **Conclusão sem código: foto + justificativa** (RN-DLV1-04, v1.2): `POST /courier/deliveries/{id}/proof` (multipart, imagem conferida) guarda a foto no S3 privado; sem ela, `delivery.photo_required`. A loja vê a foto em `GET /seller/orders/{id}/delivery/proof` (Portal: "Ver foto da entrega"). Cinco códigos errados bloqueiam (CA-DLV1-02).
- Vasilhame: `received` ou `sold` antes de concluir; o vasilhame vendido é cobrado como item da loja. Item 18+ sem documento volta com estorno via `IOrderDeliveries.RemoveLinesAsync` (taxa não volta).
- **Rastreio por polling** (`GET /me/orders/{id}/tracking` a cada 10 s; o app do entregador envia a posição a cada 10 s só com entrega em andamento). CA-DLV1-06 testado pela API, sem SignalR (F2-BE-05). Posições apagadas após 30 dias (job de hora em hora).
- Dados de demonstração: Bruno (`11900000015`) é entregador da pizzaria e a Ana tem endereço salvo.
- **v1.2**: MAWI Entregador ganhou "Abrir no mapa" (app de mapas do aparelho: `maps:` no iOS, `geo:` no Android, OpenStreetMap na web), "Ligar" e telefone formatado; o App MAWI mostra o **mapa do rastreio** com o pino do entregador (mosaico de tiles OpenStreetMap, sem biblioteca nativa, endereço dos tiles em `EXPO_PUBLIC_MAP_TILES`). Provisório até o ADR-004: em produção os tiles precisam de um provedor próprio ou pago (a política do OSM não permite uso pesado).

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial para a F2 | Claude |
| 2026-12-15 | 1.0 | Aprovada pelo dono do produto ("pode fazer tudo"); pontos em aberto seguem o proposto: código a partir de R$ 100 e sempre em gás e 18+; vasilhame vendido como item da loja; lembrete de recompra só no app | Dono do produto |
| 2026-12-15 | 1.1 | Implementada (backend, telas e testes); divergências e decisões em §9.1 | Claude |
| 2026-12-15 | 1.2 | Foto de prova na entrega sem código; mapa do rastreio no App MAWI; navegação e ligação no MAWI Entregador | Claude |
