# SPEC-SEL-002 — Horário de funcionamento, abrir/fechar e pausa da loja

Status: Aprovada (dono do produto, 2026-12-15) · Implementada (v1.1)
Módulo: `sellers` · Fase: F1 (F1-WEB-01 "horários", F1-APP-02 "abrir/fechar/pausar") · Autor: Claude · Data: 2026-12-15
Specs relacionadas: [docs/32 §2](../32-delivery.md), [SPEC-SEL-001](SPEC-SEL-001-cadastro-de-loja.md), [SPEC-CAT-001](SPEC-CAT-001-catalogo.md) (RN-CAT-04), [docs/12](../12-integracao-mawi-gestao.md) (escopo `store:write`)

## 1. Contexto e problema
O cardápio só pode receber pedido com a loja **aberta** (RN-CAT-04). Hoje "aberta" é provisório: a loja visível é tratada como aberta o tempo todo. O lojista precisa dizer quando abre e fecha, e, no rush ou num imprevisto, **parar de receber pedidos por alguns minutos** sem sumir do app. Atores: dono/gerente (horários), qualquer membro da equipe (pausa rápida), consumidor (vê "Fechada — abre às 18h").

## 2. Histórias de usuário
- Como **dono de restaurante**, quero cadastrar o horário de cada dia da semana (com mais de um turno), para o app abrir e fechar a loja sozinho.
- Como **atendente**, quero pausar a loja por 15, 30 ou 60 minutos em um toque no MAWI Parceiro, para segurar a fila na sexta à noite.
- Como **dono**, quero fechar a loja agora (imprevisto) e reabrir quando quiser, para não depender do horário cadastrado.
- Como **consumidor**, quero ver se a loja está aberta, fechada ou pausada e quando volta, para não montar pedido à toa.

## 3. Regras de negócio
- RN-SEL2-01: Horário semanal por dia (0 a 3 turnos por dia, `HH:mm`–`HH:mm`, na hora local da cidade da loja); turno que passa da meia-noite pertence ao dia em que começa (ex.: sex 18:00–02:00).
- RN-SEL2-02: Feriados e exceções: datas com horário próprio ou "fechado o dia todo".
- RN-SEL2-03: Estado efetivo = **fechada manualmente** (até reabrir) › **pausada** (até o fim da pausa) › horário do dia (aberta/fechada). Só loja visível (aprovada e em cidade aberta) pode estar aberta.
- RN-SEL2-04: Pausa de 15, 30 ou 60 min (lista configurável por cidade); pode ser encerrada antes; não acumula (nova pausa substitui).
- RN-SEL2-05: Horário: dono/gerente. Pausar/retomar e fechar/reabrir agora: qualquer membro (atendente incluso), registrado na auditoria (quem, quando, motivo opcional).
- RN-SEL2-06: A F2 usará o estado para aceitar pedido; RN-DLV-01 (pausa automática após N pedidos sem aceite) chega com o `ordering` e usa a mesma pausa.

## 4. Critérios de aceite
- CA-SEL2-01: **Dado** uma loja com horário seg 11:00–15:00 e 18:00–23:00, **quando** são seg 16:00 na cidade da loja, **então** o cardápio público mostra a loja "fechada — abre às 18:00" e os itens indisponíveis.
- CA-SEL2-02: **Dado** a loja aberta, **quando** um atendente pausa por 30 min, **então** a loja fica "pausada até HH:mm" e volta sozinha ao fim da pausa.
- CA-SEL2-03: **Dado** a loja fechada manualmente, **quando** chega o horário de abrir, **então** continua fechada até alguém reabrir.
- CA-SEL2-04: **Dado** um turno sex 18:00–02:00, **quando** é sáb 01:30, **então** a loja está aberta.
- CA-SEL2-05: **Dado** um atendente, **quando** tenta alterar o horário semanal, **então** recebe `sellers.role_forbidden`.

## 5. Fora do escopo
- Pausa automática por pedidos não aceitos (RN-DLV-01) — F2, `ordering`.
- Tempo de preparo, pedido mínimo e modos de entrega — entram com o checkout (F2).
- Abrir/fechar pelo MAWI Gestão (escopo `store:write`) — F3, API de Parceiros.

## 6. Plano técnico
### 6.1 Domínio
`Seller` ganha `OpeningHours` (VO: turnos por dia da semana + exceções por data), `ManualClosure` (desde, por quem) e `Pause` (até, por quem). Serviço de domínio `StoreClock.StatusAt(utcNow, timeZone)` → `Open | Closed(nextOpening) | Paused(until) | ClosedManually`. Eventos `StoreOpened`, `StoreClosed`, `StorePaused` (para tempo real na F2).
### 6.2 Aplicação
`SetOpeningHours` (dono/gerente), `PauseStore(minutes)`, `ResumeStore`, `CloseStoreNow`, `ReopenStore` (membro); consulta `GetStoreStatus`. `ISellerDirectory.GetStatusAsync(sellerId)` para o catálogo trocar o "loja aberta" provisório.
### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| GET/PUT | `/api/v1/seller/opening-hours` | dono/gerente (GET: membro) | sellers | PUT sim | 200/204 |
| POST | `/api/v1/seller/pause` (`{ minutes }`) \| `/resume` | membro | sellers | sim | 204 |
| POST | `/api/v1/seller/close-now` \| `/reopen` | membro | sellers | sim | 204 |
| GET | `/api/v1/public/sellers/{slug}` | anônimo | sellers | — | 200 (passa a trazer `status` e `nextChange`) |
### 6.4 Banco
`sellers.opening_hours` (jsonb), `sellers.manual_closure_at/by`, `sellers.paused_until/by`. Sem tabela nova. Migração aditiva.
### 6.5 Integrações e eventos
Catálogo consulta o status ao montar o cardápio público (RN-CAT-04). Eventos publicados para o tempo real (F2-BE-05).
### 6.6 Frontend
Portal do Parceiro: aba "Horários" (grade semanal com turnos, exceções) e chave aberta/pausada no topo. MAWI Parceiro: botão grande "Pausar 15/30/60 min", "Fechar agora"/"Reabrir". App MAWI e site: selo "Aberta", "Fechada — abre às…", "Pausada até…".
### 6.7 Segurança e LGPD
Sem dado pessoal novo. Ações de pausa/fechamento entram na trilha de auditoria (SPEC-AUD-001).
### 6.8 Observabilidade
Pausas por loja/dia, tempo total pausado, lojas fechadas manualmente há mais de 24 h (alerta para o operador da cidade).

## 7. Plano de testes
| CA | Tipo de teste | Nome do teste |
|---|---|---|
| CA-SEL2-01, 03, 04 | Unidade (`StoreClock`) | `CA_SEL2_0x_...` |
| CA-SEL2-02, 05 | Integração | `CA_SEL2_0x_...` |
| Pausar pelo app | E2E | `pausa-da-loja` |

## 8. Tarefas
- [x] BE horário, pausa e fechamento manual no `sellers`; catálogo passa a usar o status
- [x] FE Portal: aba Horários; MAWI Parceiro: pausar/fechar; App/site: selo de status
- [x] QA testes da seção 7

## 9. Pontos em aberto (para o dono)
1. Durações da pausa: 15/30/60 min estão bons? Pausa sem fim ("até eu voltar") deve existir ou é o "fechar agora"?
2. Fechamento manual por mais de 24 h deve avisar o operador da cidade?

### 9.1 Notas da implementação (v1.1)
- Horário em `sellers.sellers.opening_hours` (jsonb); estado calculado em `StoreClock` (fechamento manual > pausa > horário), no fuso `America/Sao_Paulo`.
- **Loja sem horário cadastrado conta como aberta** (compatível com as lojas da F1); o Portal avisa na aba Horários.
- Rotas: `GET/PUT /seller/opening-hours`, `POST /seller/pause` (`minutes` 15/30/60), `POST /seller/resume`, `/seller/close-now`, `/seller/reopen`; todas devolvem o status. Pausa automática (RN-ORD-06) via `IStoreAvailability`, auditada como `seller.paused_automatically`.
- Selo de status no cardápio público (App, site) e na página da loja; o MAWI Parceiro e o Portal têm os botões de pausar/fechar.
- Exceções por data (feriados): na API e, desde a v1.2, na aba Horários do Portal (data, "fechado o dia todo" ou um turno).

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial (lacuna encontrada ao implementar a SPEC-CAT-001) | Claude |
| 2026-12-15 | 1.0 | Aprovada pelo dono do produto ("pode fazer tudo"); pontos em aberto seguem o proposto: pausas de 15/30/60 min (sem pausa sem fim: para isso há o "fechar agora"); fechamento manual > 24 h só aparece no log por enquanto | Dono do produto |
| 2026-12-15 | 1.1 | Implementada (backend, telas e testes); divergências e decisões em §9.1 | Claude |
| 2026-12-15 | 1.2 | Tela de feriados e datas especiais no Portal | Claude |
