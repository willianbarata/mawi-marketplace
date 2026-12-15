# Specs

Cada funcionalidade só é implementada com a spec **Aprovada** (CLAUDE.md, regra 1). Modelo: [templates/spec-funcionalidade.md](../templates/spec-funcionalidade.md).

## F1 — Contas, vendedores, cidades, categorias e catálogo
| Spec | Módulo | Checklist | Status |
|---|---|---|---|
| [SPEC-IDN-001](SPEC-IDN-001-login-e-conta.md) — Login por telefone e conta única | `identity` | F1-BE-01, F1-APP-01/02 | **Aprovada** |
| [SPEC-SEL-001](SPEC-SEL-001-cadastro-de-loja.md) — Cadastro, verificação e equipe da loja | `sellers` | F1-BE-02, F1-WEB-01/02 | **Aprovada** |
| [SPEC-GEO-001](SPEC-GEO-001-cidades-enderecos-areas.md) — Cidades, endereços e áreas de entrega | `geo` | F1-BE-03, F1-APP-01 | **Aprovada** |
| [SPEC-TAX-001](SPEC-TAX-001-categorias.md) — Árvore de categorias e regras | `taxonomy` | F1-BE-04, F1-WEB-02 | **Aprovada** |
| [SPEC-CAT-001](SPEC-CAT-001-catalogo.md) — Cardápio, complementos e disponibilidade | `catalog` | F1-BE-05, F1-APP-02 | **Aprovada** |
| [SPEC-AUD-001](SPEC-AUD-001-auditoria-e-registros-de-acesso.md) — Auditoria e registros de acesso | `audit` | F1-BE-06 | **Aprovada** |
| [SPEC-SEL-002](SPEC-SEL-002-horario-e-pausa-da-loja.md) — Horário, abrir/fechar e pausa da loja | `sellers` | F1-WEB-01, F1-APP-02 | **Aprovada** · implementada (v1.1) |

Ordem de implementação proposta: IDN → SEL → AUD → TAX → GEO → CAT (cada uma depende das anteriores).

## F2 — Entrega (M1)
| Spec | Módulo | Checklist | Status |
|---|---|---|---|
| [SPEC-ORD-001](SPEC-ORD-001-pedido-delivery.md) — Carrinho, checkout e pedido de delivery | `ordering` | F2-BE-01, F2-APP-01/02 | **Aprovada** · implementada (v1.1) |
| [SPEC-PAY-001](SPEC-PAY-001-pagamentos.md) — Pix, cartão, na entrega, split e estorno | `payments` | F2-BE-02 | **Aprovada** · implementada com PSP simulado (v1.1); adaptador real depende do ADR-005 |
| [SPEC-DLV-001](SPEC-DLV-001-entrega-propria.md) — Entrega pela loja, rastreio, código e vasilhame | `delivery` | F2-BE-03/04, F2-APP-03 | **Aprovada** · implementada (v1.1) |
| [SPEC-RT-001](SPEC-RT-001-tempo-real-e-push.md) — Tempo real (SignalR) e push do pedido | `notifications` | F2-BE-05 | **Aprovada** · implementada (v1.0) |
| [SPEC-REV-001](SPEC-REV-001-avaliacoes-de-loja-e-entregador.md) — Avaliação de loja e entregador | `reviews` | F2-BE-06, F2-APP-01 | **Aprovada** · implementada (v1.0) |
| [SPEC-FIN-001](SPEC-FIN-001-financeiro-da-loja.md) — Financeiro da loja (extrato, débitos, CSV, NFS-e) | `finance` | F2-BE-07 | **Aprovada** · implementada (v1.0) |
| [SPEC-SUP-001](SPEC-SUP-001-suporte-e-reembolso.md) — Suporte: chamados por pedido e reembolso auditado | `support` | F2-BE-08 | **Aprovada** · implementada (v1.0) |
| [SPEC-WEB-001](SPEC-WEB-001-site-indexavel-e-pedido-web.md) — Site indexável (SEO/SSR) e pedido pela web | `web`, `sellers` | F2-WEB-01 | **Aprovada** · implementada (v1.0) |
| [SPEC-SEL-003](SPEC-SEL-003-identidade-visual-da-loja.md) — Identidade visual da loja (logo e capa) | `sellers`, `catalog`, `web` | pendência `F1-BE-02` | **Aprovada** · implementada (v1.0) |

Bloco A (F2) concluído em todas as etapas sem dependências externas (Etapas 1 a 6). Etapas 7–10 aguardam contas externas / ADRs (SMS/Google/Apple, ADR-005 PSP, ADR-004 Mapas, repositório remoto); próximo bloco implementável sem bloqueio externo: Bloco B — Etapa 11 (Catálogo de varejo, `SPEC-CAT-002`).
