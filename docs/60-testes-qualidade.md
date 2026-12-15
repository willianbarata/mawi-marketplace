# 60 — Testes e qualidade

Status: Rascunho v0.1 · 2026-12-14

Segue a estratégia do MAWI Gestão (`../Ecommerce/docs/60-testes-qualidade-rotinas.md`): pirâmide, Testcontainers, contrato do OpenAPI, segurança no CI. Diferenças e adições abaixo.

## 1. Tipos de teste
| Tipo | Ferramentas | O que cobre |
|---|---|---|
| Unidade (domínio) | xUnit, Shouldly | Preço, comissão, split, cupons, frete, máquinas de estado de pedido, custódia, carteira |
| Arquitetura | NetArchTest | Dependências entre camadas e módulos; nenhuma referência a projetos do MAWI Gestão |
| Integração | WebApplicationFactory + Testcontainers (PostGIS, Redis, motor de busca) | Endpoints, EF, Outbox, idempotência, concorrência (estoque, cupom) |
| **Isolamento entre vendedores** | Suíte própria, descoberta por reflexão | **Todo** endpoint `/seller/*`, `/courier/*` e `/me/*` × usuário A/B. Bloqueante no PR |
| PSP | Adaptador simulado + sandbox noturno | Split, custódia, estorno parcial, webhook repetido |
| Geo | Casos com coordenadas reais da cidade piloto | Área por raio, polígono, bairro, borda de área |
| Web | Vitest + Testing Library + Playwright | Componentes, SEO (dados estruturados válidos), fluxos |
| Mobile | Jest + React Native Testing Library + **Maestro** (E2E em emulador) | Componentes e fluxos críticos no Android e iOS |
| Carga | k6 | Busca, home da cidade, checkout, sexta à noite do delivery, rastreio |
| Segurança | ZAP, CodeQL, gitleaks, auditoria de dependências | Vulnerabilidades e segredos |

## 2. Fluxos E2E críticos
1. Anunciar no Desapega pelo app (foto → categoria → publicar) e aparecer na busca da web.
2. Chat + compra protegida com código de entrega + liberação ao vendedor.
3. Pedido de restaurante com complementos, aceite no Parceiro, entrega própria, avaliação.
4. Gás: troca de vasilhame, entrega pela revenda, lembrete de recompra.
5. Farmácia: item com receita aprovado e item recusado com estorno parcial.
6. Carrinho com 2 lojas, recusa de uma, estorno parcial.
7. Arrependimento em Lojas até o reembolso.
8. Entregador da rede: oferta, recusa, aceite pelo próximo, rastreio, entrega com código.
9. Integração: pedido criado no marketplace aparece no MAWI Gestão via webhook (ambiente de staging dos dois).
10. Moderação: anúncio proibido recusado; denúncias despublicam; recurso.

## 3. Metas de carga (por cidade de 200 mil habitantes)
- Busca e home: p95 < 300 ms com 500 usuários simultâneos.
- Checkout: p95 < 800 ms (sem o tempo do PSP), 20 pedidos/min sustentados e picos de 60/min.
- Rastreio: 300 entregadores enviando posição a cada 5 s.

## 4. Definition of Done
Igual ao MAWI Gestão, mais: endpoint novo na suíte de isolamento entre vendedores; regras do 03 cobertas por CA quando a funcionalidade toca categoria regulada; tela nova no app com estados obrigatórios (50 §6) testada em Android e iOS.
