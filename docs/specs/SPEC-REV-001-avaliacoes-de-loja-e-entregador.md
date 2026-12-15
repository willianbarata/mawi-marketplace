# SPEC-REV-001 — Avaliação de loja e entregador após o pedido

Status: **Aprovada · implementada (v1.0)** (aprovada pelo dono em 2026-12-15)
Módulo: `reviews` · Fase: F2 (F2-BE-06, parte de F2-APP-01) · Autor: Claude · Data: 2026-12-15
Specs relacionadas: [docs/20 §20.5](../20-nucleo.md), [docs/32](../32-delivery.md), [SPEC-ORD-001](SPEC-ORD-001-pedido-delivery.md), [SPEC-DLV-001](SPEC-DLV-001-entrega-propria.md)

## 1. Contexto e problema
O fluxo do consumidor termina em "avaliar" (docs/01, jornada do delivery) e a home usa "avaliação" como filtro e ordenação (docs/32). Sem avaliação, o consumidor não distingue loja boa de ruim e a loja não recebe retorno. Avaliações entre comprador e vendedor do Desapega ficam para a F3 (mesmo módulo, outra spec).

Atores: A02 consumidor, A03 loja (dono/gerente responde), entregador da loja (vê a própria média), operador de moderação.

## 2. Histórias de usuário
- Como **consumidor**, quero dar nota à loja e ao entregador depois de receber o pedido, com um comentário opcional.
- Como **consumidor**, quero ver a nota e os comentários recentes da loja antes de pedir.
- Como **dono**, quero responder uma avaliação publicamente.
- Como **operador**, quero tirar do ar avaliação com ofensa ou dado pessoal.

## 3. Regras de negócio
- RN-REV-01 (docs/20): Só avalia quem transacionou: pedido **entregue**, do próprio consumidor. Uma avaliação da loja e uma do entregador por pedido. Editável por **7 dias** após o envio; depois, fixa.
- RN-REV-02 (docs/20): A loja responde publicamente **uma vez** por avaliação (dono ou gerente). Ofensa ou dado pessoal vai para a moderação.
- RN-REV-03: Prazo para avaliar: até **14 dias** após a entrega.
- RN-REV-04: Nota de 1 a 5 estrelas; comentário opcional de até 500 caracteres; para a loja, marcadores opcionais (ex.: "chegou quente", "embalagem boa", "demorou").
- RN-REV-05: Nota pública da loja = média das notas dos últimos **180 dias**, com peso maior para as recentes (peso 2 nos últimos 30 dias), exibida com uma casa decimal e o número de avaliações. Com menos de **5** avaliações, a loja aparece como "Nova" em vez da nota.
- RN-REV-06: Comentário passa por filtro automático (telefone, e-mail, CPF, palavrões da lista da moderação). Se cair no filtro, a nota conta, mas o texto só aparece depois da revisão do operador.
- RN-REV-07: A avaliação do entregador é visível só para a loja dele e para o próprio entregador (sem nome do consumidor). Não vira punição automática (docs/03 §5: entregador autônomo).
- RN-REV-08: Pedido cancelado, recusado ou expirado não pode ser avaliado (o consumidor pode abrir suporte).

## 4. Critérios de aceite (viram testes)
- CA-REV-01: **Dado** um pedido entregue do consumidor, **quando** ele envia 4 estrelas para a loja, **então** a avaliação é salva e a nota da loja passa a considerá-la.
- CA-REV-02: **Dado** um pedido em preparo, cancelado ou de outra pessoa, **quando** o consumidor tenta avaliar, **então** recebe `reviews.not_allowed`.
- CA-REV-03: **Dado** uma avaliação feita há 8 dias, **quando** o consumidor tenta editar, **então** recebe `reviews.edit_window_closed`.
- CA-REV-04: **Dado** uma segunda avaliação da loja no mesmo pedido, **quando** enviada, **então** substitui a primeira dentro de 7 dias (não cria outra).
- CA-REV-05: **Dado** uma avaliação respondida pela loja, **quando** o gerente tenta responder de novo, **então** recebe `reviews.already_answered`; atendente não pode responder.
- CA-REV-06: **Dado** um comentário com telefone, **quando** enviado, **então** a nota conta, o texto fica "em moderação" e não aparece na página pública até o operador aprovar.
- CA-REV-07: **Dado** uma loja com 4 avaliações, **quando** a página pública é aberta, **então** mostra "Nova"; com 5, mostra a média com uma casa.
- CA-REV-08: **Dado** a avaliação do entregador, **quando** a loja B consulta, **então** não vê; a loja do entregador vê sem o nome do consumidor.

## 5. Fora do escopo
- Avaliação entre comprador e vendedor do Desapega (F3).
- Reputação com taxas operacionais (cancelamento, atraso, disputa): entra com a busca (F4).
- Fotos na avaliação.

## 6. Plano técnico
### 6.1 Domínio
`Review` (raiz): pedido, autor, alvo (`store` | `courier`), alvo id, nota, marcadores, comentário, estado do texto (`visible` | `in_moderation` | `removed`), resposta (texto, quem, quando), criado/editado em. Invariantes: janela de edição, uma resposta. `StoreRating` (projeção): soma ponderada e contagem por loja, recalculada por evento.
### 6.2 Aplicação
- `SubmitReview` (consumidor; consulta o pedido por `IOrderReviews` no contrato do `ordering`: entregue, dono, data de entrega, loja e entregador).
- `AnswerReview` (dono/gerente da loja), `ListStoreReviews` (público, paginado), `ListMyStoreReviews` (portal), `ListCourierReviews` (loja/entregador), `ModerateReview` (operador com `reviews.moderate`).
### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
| PUT | `/me/orders/{id}/reviews/{target}` | consumidor | reviews | sim | 200 `ReviewDto` |
| GET | `/me/orders/{id}/reviews` | consumidor | reviews | — | 200 |
| GET | `/public/sellers/{slug}/reviews` | público | reviews | — | 200 paginado + nota |
| GET | `/seller/reviews` | membro da loja | reviews | — | 200 paginado |
| POST | `/seller/reviews/{id}/answer` | dono/gerente | reviews | sim | 200 |
| GET | `/admin/reviews/moderation` · POST `/admin/reviews/{id}/approve|remove` | `reviews.moderate` | reviews | sim | 200 |
### 6.4 Banco
Schema `reviews`: `reviews` (único por pedido + alvo; `seller_id` para o filtro global nas rotas da loja), `store_ratings` (por `seller_id`). Índices: (`seller_id`, `created_at desc`), (`text_state`).
### 6.5 Integrações e eventos
Publica `ReviewSubmitted` (Outbox) → recalcula `StoreRating`; a busca (F4) consumirá a nota. O `ordering` passa a expor `IOrderReviews` no contrato.
### 6.6 Frontend
- App MAWI e web: depois de "Entregue", card "Como foi?" com estrelas para loja e entregador; página da loja mostra nota (ou "Nova") e comentários recentes.
- Portal do Parceiro: aba "Avaliações" com resposta (dono/gerente) e média do entregador.
- Backoffice: fila de moderação.
### 6.7 Segurança e LGPD
Página pública mostra só o primeiro nome do consumidor. Exclusão de conta (RN-IDN-04) anonimiza o autor e mantém a nota. Filtro de dado pessoal no texto (RN-REV-06). Moderação auditada.
### 6.8 Observabilidade
Métricas: avaliações/dia, taxa de avaliação por pedido entregue, % em moderação, tempo na fila de moderação.

## 7. Plano de testes
| CA | Tipo de teste | Nome do teste |
|---|---|---|
| CA-REV-01..08 | Integração | `CA_REV_01_...` a `CA_REV_08_...` |
| RN-REV-05 | Unidade | `RN_REV_05_Media_ponderada_por_recencia` |
| Fluxo | E2E | `avaliacao.spec.ts` (pedido entregue → avaliar → nota na página da loja) |

## 8. Tarefas
- [x] BE módulo `reviews` (domínio, aplicação, API, migração) + contrato `IOrderReviews` no `ordering` e `IDeliveryReviews` no `delivery`
- [x] BE filtro de texto e fila de moderação
- [x] FE avaliação no App MAWI e na web; nota na página da loja
- [x] FE aba Avaliações no Portal do Parceiro; moderação no backoffice
- [x] QA testes dos CA, isolamento entre vendedores e E2E

## 9. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-15 | 0.1 | Proposta inicial | Claude |
| 2026-12-15 | 1.0 | Implementação completa: módulo `reviews`, `IOrderReviews`/`IDeliveryReviews`, `UPSERT` atômico de `store_ratings`, filtro automático, moderação auditada, telas no App MAWI, site, Portal e Backoffice, testes unitários/integração/isolamento e E2E `avaliacao.spec.ts` | Antigravity |
