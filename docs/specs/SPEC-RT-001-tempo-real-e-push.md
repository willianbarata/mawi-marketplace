# SPEC-RT-001 — Tempo real (SignalR) e push do pedido

Status: **Aprovada · implementada (v1.0)** (aprovada pelo dono em 2026-12-15)
Módulo: `notifications` + hub em `Mawi.Market.Web` · Fase: F2 (F2-BE-05) · Autor: Claude · Data: 2026-12-15
Specs relacionadas: [docs/10 §6](../10-arquitetura.md), [docs/32 §3](../32-delivery.md), [docs/20 §20.8](../20-nucleo.md), [SPEC-ORD-001](SPEC-ORD-001-pedido-delivery.md), [SPEC-DLV-001](SPEC-DLV-001-entrega-propria.md)

## 1. Contexto e problema
Hoje tudo é **polling**: a loja consulta a fila a cada 10 s, o consumidor o pedido a cada 5–10 s e o rastreio a cada 10 s. Funciona (teste de carga "sexta à noite" dentro da meta), mas:
- pedido novo leva até 10 s para tocar na loja, e **com o app fechado não toca** (RN-DLV-02 pede som contínuo + push de alta prioridade);
- o consumidor só sabe que o pedido saiu se estiver com a tela aberta;
- cada tela aberta gera requisições mesmo sem mudança.

Atores: A02 consumidor (App MAWI/web), A03 loja (Portal do Parceiro e MAWI Parceiro), entregador da loja (MAWI Entregador).

## 2. Histórias de usuário
- Como **atendente**, quero que o pedido novo apareça e toque na hora, mesmo com o app do celular fechado, para aceitar dentro dos 8 min.
- Como **consumidor**, quero receber aviso quando o pedido for aceito, sair para entrega e chegar, sem ficar com o app aberto.
- Como **consumidor**, quero ver o entregador andar no mapa sem atraso perceptível.
- Como **entregador**, quero ser avisado quando um pedido me for atribuído.

## 3. Regras de negócio
- RN-RT-01: Canais por **grupo**: `seller:{id}` (membros da loja com papel de frente), `order:{id}` (dono do pedido), `courier:{accountId}`. Entrar num grupo exige a mesma autorização da rota REST equivalente; o servidor decide os grupos pelo token, o cliente não escolhe.
- RN-RT-02: O evento leva só **o que mudou** (id, status, número, horário); a tela busca o detalhe pela API REST. Nenhum dado pessoal (telefone, endereço) trafega no hub.
- RN-RT-03: O polling continua como **plano B**: sem conexão de tempo real, a tela volta ao intervalo atual; com conexão, o polling cai para 60 s (só para corrigir perda de evento).
- RN-RT-04: Push só para eventos transacionais (pedido novo, aceito, recusado/expirado, saiu, entregue, atribuído ao entregador, troca de item pendente). Não depende de consentimento de marketing (docs/20 §20.8). O usuário pode desligar por tipo, exceto "pedido novo" para quem está de plantão na loja.
- RN-RT-05: Pedido novo na loja: push de **alta prioridade** com som próprio para os membros de frente com o app instalado; no portal web, som contínuo até alguém aceitar ou recusar (RN-DLV-02).
- RN-RT-06: Posição do entregador vai ao grupo do pedido no máximo a cada 5 s; fora de "saiu para entrega" nada é enviado (RN-DLV1-03).
- RN-RT-07: Token de push é por aparelho (o mesmo `deviceId` do login, SPEC-IDN-001) e é apagado no logout, na revogação do aparelho e quando o provedor responder "não registrado".

## 4. Critérios de aceite (viram testes)
- CA-RT-01: **Dado** um atendente conectado ao hub da loja, **quando** um consumidor faz um pedido, **então** o atendente recebe `order.placed` em até 2 s.
- CA-RT-02: **Dado** um usuário que não é membro da loja B, **quando** ele tenta entrar no grupo `seller:B`, **então** a entrada é recusada e ele não recebe eventos da loja B.
- CA-RT-03: **Dado** o consumidor conectado ao pedido, **quando** a loja aceita, **então** ele recebe `order.status_changed` com o novo status, sem telefone nem endereço no evento.
- CA-RT-04: **Dado** um aparelho com token de push registrado e o app fechado, **quando** chega pedido novo na loja, **então** é enviado um push de alta prioridade com som `pedido_novo`.
- CA-RT-05: **Dado** um aparelho que fez logout, **quando** chega um evento, **então** nenhum push é enviado para o token antigo.
- CA-RT-06: **Dado** a entrega em andamento, **quando** o entregador envia a posição, **então** o consumidor do pedido recebe `delivery.position`; **dado** a entrega concluída, nenhuma posição é transmitida.
- CA-RT-07: **Dado** o hub fora do ar, **quando** a tela de pedidos da loja está aberta, **então** ela continua atualizando por polling (sem erro para o usuário).

## 5. Fora do escopo
- Chat entre consumidor e loja (F3, grupo `conversation:{id}`).
- WhatsApp, e-mail e SMS transacionais (ficam em `notifications`, outra spec).
- Rede MAWI de entregadores e ofertas de corrida (F5).

## 6. Plano técnico
### 6.1 Domínio
`notifications`: `DeviceToken` (conta, aparelho, plataforma, token, criado/visto em) e `NotificationPreference` (conta, tipo, ligado). Sem agregados de pedido aqui: o módulo só reage a eventos.
### 6.2 Aplicação
- `RegisterDeviceToken` / `RemoveDeviceToken` (conta autenticada).
- Manipuladores dos eventos de integração já publicados: `OrderPlaced`, `OrderStatusChanged`, `DeliveryStarted`, `DeliveryCompleted`, `CourierAssigned` (novo, publicado pelo `delivery`), `SubstitutionProposed` → montam a mensagem e chamam `IRealtimePublisher` e `IPushSender`.
- Portas: `IRealtimePublisher` (implementação SignalR) e `IPushSender` (Expo Push; simulado em desenvolvimento e nos testes).
### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| WS | `/hubs/market` | autenticado | web | — | grupos decididos pelo servidor |
| PUT | `/me/devices/{deviceId}/push-token` | autenticado | notifications | sim | 204 |
| DELETE | `/me/devices/{deviceId}/push-token` | autenticado | notifications | sim | 204 |
| GET/PUT | `/me/notification-preferences` | autenticado | notifications | sim | lista de tipos |
### 6.4 Banco
Schema `notifications`: `device_tokens` (único por conta + aparelho), `preferences`. Sem `seller_id` (dado da conta).
### 6.5 Integrações e eventos
- SignalR com **backplane Redis** (já no docker-compose, porta 6380) para rodar mais de uma instância da API.
- Push pelo **Expo Push Service** (gratuito, sem SDK pago); em produção exige credenciais FCM/APNs do MAWI — **decisão do dono** (conta Apple/Google da empresa).
- Eventos consumidos via Outbox (já existente); entrega ao hub fora da transação.
### 6.6 Frontend
- Pacote `packages/realtime` (cliente `@microsoft/signalr`, MIT) com `useRealtime(group)` que invalida as consultas do TanStack Query ao receber evento.
- Portal do Parceiro: som contínuo no pedido novo até aceitar/recusar.
- Apps Expo: `expo-notifications` para registrar o token e tocar som; tela de preferências em "Conta".
### 6.7 Segurança e LGPD
Eventos sem dado pessoal (RN-RT-02). Token de push é dado do aparelho: apagado no logout/revogação. Conexões autenticadas com o mesmo JWT (curto) da API; reconexão renova o token.
### 6.8 Observabilidade
Métricas: conexões ativas, eventos/s por tipo, atraso evento→entrega (p95), push enviados/falhos. Alerta: atraso p95 > 5 s ou taxa de falha de push > 5%.

## 7. Plano de testes
| CA | Tipo de teste | Nome do teste |
|---|---|---|
| CA-RT-01 | Integração (cliente SignalR em memória) | `CA_RT_01_Pedido_novo_chega_ao_hub_da_loja` |
| CA-RT-02 | Integração | `CA_RT_02_Nao_membro_nao_entra_no_grupo_da_loja` |
| CA-RT-03 | Integração | `CA_RT_03_Evento_de_status_sem_dado_pessoal` |
| CA-RT-04 | Integração (push simulado) | `CA_RT_04_Pedido_novo_envia_push_alta_prioridade_com_som_pedido_novo` |
| CA-RT-05 | Integração (push simulado) | `CA_RT_05_Logout_apaga_token_e_nao_recebe_mais_push` |
| CA-RT-06 | Integração | `CA_RT_06_Posicao_so_com_entrega_em_andamento` |
| RN-RT-04/07 | Integração | `RN_RT_04_e_RN_RT_07_Preferencias_entregador_e_token_nao_registrado` |
| CA-RT-07 | E2E (Playwright, hub bloqueado) | `e2e/tests/tempo-real.spec.ts` |
| Carga | `e2e/load/tracking-load.mjs` | 300 entregadores enviando posição a cada 5 s (p95 91,8 ms, 0 erros) |

## 8. Tarefas
- [x] BE hub SignalR + backplane Redis + autorização de grupos
- [x] BE módulo `notifications` (tokens, preferências, push Expo com adaptador simulado)
- [x] BE evento `CourierAssigned` no `delivery` (e `SubstitutionProposed` no `ordering`, `SessionRevoked` no `identity`)
- [x] FE `packages/realtime` + troca do polling nas telas de pedidos (portal, parceiro, MAWI, entregador)
- [x] FE som contínuo no portal e `expo-notifications` nos apps + tela de preferências
- [x] QA testes dos CA + carga do rastreio

## 9. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial | Claude |
| 2026-12-15 | 1.0 | Aprovada e implementada (SignalR + Redis backplane, módulo `notifications`, Expo Push + simulado, `packages/realtime`, som contínuo, E2E e carga de rastreio) | Antigravity |
