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

## F3 — Lojas (marketplace) + conector
| Spec | Módulo | Checklist | Status |
|---|---|---|---|
| [SPEC-CAT-002](SPEC-CAT-002-catalogo-varejo.md) — Catálogo de varejo: variações, estoque e importação CSV/XLSX | `catalog`, `ordering`, `taxonomy` | Etapa 11 (F3) | **Aprovada** · implementada (v1.0) |
| [SPEC-MKT-001](SPEC-MKT-001-carrinho-multiloja-e-recusa-parcial.md) — Carrinho com várias lojas, split e recusa parcial | `ordering`, `payments`, `web` | Etapa 12 (`F3-BE-01`) | **Aprovada** · implementada (v1.0) |
| [SPEC-MKT-002](SPEC-MKT-002-devolucao-e-arrependimento.md) — Prazo de aceite em Lojas, devolução e arrependimento | `ordering`, `web`, `partner-web` | Etapa 13 (`F3-BE-02`) | **Aprovada** · implementada (v1.0) |
| [SPEC-SRC-001](SPEC-SRC-001-busca-produtos-e-lojas.md) — Módulo `search`: índice de produtos e lojas com facetas e distância | `search`, `web` | Etapa 14 (`F3-BE-03`) | **Aprovada** · implementada (v1.0) |
| [SPEC-PRT-001](SPEC-PRT-001-api-de-parceiros.md) — API de Parceiros: aplicações, OAuth por loja, escopos e webhooks assinados | `partners`, `backoffice`, `partner-web` | Etapa 15 (`F3-BE-04`) | **Aprovada** · implementada (v1.0) |
| [SPEC-INT-001](SPEC-INT-001-conector-mawi-gestao.md) — Conector MAWI Gestão ↔ MAWI Marketplace (contrato) | Conector (repo MAWI Gestão) | Etapa 16 (`F3-BE-05`) | **Aprovada** · contrato v1.0 (código no repo MAWI Gestão) |

## F4 — Desapega (M2)
| Spec | Módulo | Checklist | Status |
|---|---|---|---|
| [SPEC-CLS-001](SPEC-CLS-001-ciclo-do-anuncio.md) — Módulo `listings`: ciclo do anúncio no Desapega | `listings`, `taxonomy`, `web` | Etapa 18 (`F4-BE-01`) | **Aprovada** · implementada (v1.0) |
| [SPEC-TNS-001](SPEC-TNS-001-confianca-moderacao-e-denuncias.md) — Módulo `trust`: moderação, denúncias, proibidos e bloqueios | `trust`, `listings`, `identity`, `backoffice`, `web` | Etapa 19 (`F4-BE-03`, `F4-WEB-02`) | **Aprovada** · implementada (v1.0) |
| [SPEC-CHT-001](SPEC-CHT-001-chat-e-propostas.md) — Módulo `chat`: conversas por anúncio, propostas e alertas de segurança | `chat`, `listings`, `trust`, `notifications`, `web` | Etapa 20 (`F4-BE-02`) | **Aprovada** · implementada (v1.0) |
| [SPEC-CLS-002](SPEC-CLS-002-busca-alertas-e-favoritos.md) — Busca do Desapega, favoritos e alertas de busca salva | `search`, `listings`, `notifications`, `web` | Etapa 21 (`F4-BE-04`) | **Aprovada** · implementada (v1.0) |
| [SPEC-ADS-001](SPEC-ADS-001-destaques-e-plano-profissional.md) — Módulo `ads`: destaques de anúncio e plano profissional | `ads`, `listings`, `search`, `trust`, `web` | Etapa 22 (`F4-BE-05`) | **Aprovada** · implementada (v1.0) |

Bloco A (F2), Bloco B (F3 — Lojas) e **Bloco C (F4 — Desapega / Marco M2)** concluídos em 100% das etapas deste repositório (Etapas 1–6, 11–17 e 18–23). Próximo bloco: **Bloco D (F5 — Rede MAWI de entregadores)** com 3 specs propostas aguardando aprovação.

## F5 — Rede MAWI de entregadores (Bloco D)
| Spec | Módulo | Checklist | Status |
|---|---|---|---|
| [SPEC-LOG-001](SPEC-LOG-001-cadastro-entregadores.md) — Módulo `couriers`: cadastro, veículos e validade de documentos | `couriers`, `backoffice`, `courier` | Etapa 24 (`F5-BE-01`) | **Aprovada** (em implementação) |
| [SPEC-LOG-002](SPEC-LOG-002-despacho-rede-mawi.md) — Despacho na Rede MAWI: ofertas sequenciais, regras públicas e rastreio | `delivery`, `couriers`, `realtime`, `partner-web` | Etapa 25 (`F5-BE-02`, `F5-QA-01`) | **Aprovada** (fila) |
| [SPEC-LOG-003](SPEC-LOG-003-carteira-ganhos-e-saque-entregador.md) — Carteira de ganhos, split, saque Pix e App Entregador completo | `couriers`, `delivery`, `courier`, `backoffice` | Etapas 26–27 (`F5-BE-03`, `F5-APP-01`) | **Aprovada** (fila) |
