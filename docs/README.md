# MAWI Marketplace — Especificação (Spec-Driven Development)

Status: Rascunho v0.1 · 2026-12-14

> **MAWI** é a marca escolhida para todos os produtos (substitui "Orbe", que já existe no mercado). A busca na internet não encontrou software com esse nome, mas **a busca no INPI (classes 9, 35, 39 e 42) e a compra dos domínios são obrigatórias** antes de investir em marca (tarefa F0-PR-01).

## Família de produtos

| Produto | O que é | Repositório | White label? |
|---|---|---|---|
| **MAWI Gestão** | SaaS de gestão multi-tenant (loja, cardápio, PDV, agenda, OS, fiscal, CRM) | `../Ecommerce` | Sim: o cliente usa a própria marca |
| **MAWI** (app e site) | Marketplace local: Desapega, Lojas e Entrega | este (`mawi-marketplace`) | **Não**: a marca é MAWI |
| **MAWI Parceiro** | App e portal do lojista no marketplace | este | Não |
| **MAWI Entregador** | App dos entregadores | este | Não |

Um lojista pode usar só o marketplace (com o MAWI Parceiro), só o MAWI Gestão, ou os dois integrados.

## Fluxo SDD
```
1. SPEC      → copiar templates/spec-funcionalidade.md para specs/, preencher regras e critérios de aceite  (índice: [specs/README.md](specs/README.md))
2. REVISÃO   → dono do produto aprova (status: Aprovada)
3. PLANO     → seção "Plano técnico" da spec
4. TAREFAS   → itens do checklist (90-roadmap-checklists.md)
5. CÓDIGO    → implementar + testes (cada CA vira ≥ 1 teste)
6. VERIFICAR → Definition of Done (60) + atualizar a spec se algo mudou
```

## Índice

| # | Documento | Conteúdo |
|---|---|---|
| 00 | [Visão do produto](00-visao-produto.md) | Problema, proposta, diferenciais contra os grandes, princípios, métricas |
| 01 | [Atores e jornadas](01-atores-jornadas.md) | Quem usa, o que faz, jornadas principais |
| 02 | [Modelo de negócio e receitas](02-modelo-negocio.md) | Comissões, taxas, destaques, clube, programa de divulgação |
| 03 | [Regulatório e compliance](03-regulatorio.md) | CDC, Marco Civil, LGPD, farmácia, gás, bebidas, itens proibidos, pagamentos, tributos |
| 10 | [Arquitetura](10-arquitetura.md) | Monólito modular, módulos, dados, geolocalização, busca, tempo real, apps |
| 11 | [Convenções](11-convencoes.md) | Nomes, API, banco, eventos, glossário |
| 12 | [Integração com o MAWI Gestão e outros sistemas](12-integracao-mawi-gestao.md) | API de Parceiros, webhooks, sincronização de catálogo e pedidos |
| 20 | [Núcleo](20-nucleo.md) | Contas, verificação de vendedores, endereços e cidades, pagamentos e carteira, avaliações, confiança e segurança, notificações, suporte e disputas, financeiro |
| 30 | [Desapega — classificados](30-classificados.md) | Anúncios, categorias e atributos, chat, destaques, compra protegida |
| 31 | [Lojas — marketplace](31-marketplace-lojas.md) | Loja, catálogo, carrinho com várias lojas, pedidos, devoluções |
| 32 | [Entrega — delivery](32-delivery.md) | Restaurantes, farmácia, mercado, água e gás, bebidas, pet; pedido em tempo real |
| 33 | [Logística e entregadores](33-logistica-entregadores.md) | Frete, despacho, entregadores próprios e da loja, rastreio, prova de entrega |
| 34 | [Benefícios e fidelidade](34-beneficios.md) | Cashback, cupons, clube MAWI+, indicação |
| 35 | [Programa de divulgação](35-programa-divulgacao.md) | Desconto de taxa por post no Instagram marcando o MAWI |
| 50 | [Frontend web e mobile](50-frontend-web-mobile.md) | Apps, telas, navegação, design system, SEO, offline |
| 60 | [Testes e qualidade](60-testes-qualidade.md) | Pirâmide, isolamento entre vendedores, fluxos E2E, carga, DoD |
| 90 | [Roadmap e checklists](90-roadmap-checklists.md) | Fases, tarefas com ID e critérios de saída |
| 91 | [Plano de execução passo a passo](91-plano-de-execucao.md) | Ordem das etapas restantes, specs a escrever e decisões que travam cada uma (guia para agentes de IA) |
| ADR | [Decisões de arquitetura](adr/README.md) | Independência, mobile, busca, mapas, PSP, ordem de lançamento |
