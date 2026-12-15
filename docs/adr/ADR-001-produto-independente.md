# ADR-001 — Produto independente do MAWI Gestão

Status: Proposta
Data: 2026-12-14

## Contexto
O MAWI Gestão já tem loja virtual, cardápio digital, delivery próprio, PDV e pagamentos, num SaaS **multi-tenant white label** (cada cliente com a própria marca, dados isolados por `tenant_id` + RLS). O marketplace é o oposto em pontos essenciais:
- uma **marca única** (MAWI) visível ao consumidor;
- o consumidor compra de **várias lojas** num carrinho, e a busca cruza todas as lojas;
- atores que não existem no Gestão: vendedor pessoa física, entregador autônomo, moderação, disputas;
- escala e picos diferentes (sexta à noite do delivery, busca pública indexada).

O dono do produto pediu que o marketplace seja **independente**, podendo ou não integrar com o Gestão.

## Opções consideradas
| Opção | Prós | Contras |
|---|---|---|
| Novos módulos dentro do MAWI Gestão | Reaproveita catálogo, pedidos e pagamentos; um deploy | Mistura um modelo multi-tenant com RLS e um modelo cross-tenant. Toda busca do marketplace furaria o isolamento por tenant. Risco de vazamento entre clientes do SaaS. Acopla os ciclos de entrega |
| **Produto separado, integração por API** | Modelos de dados certos para cada produto. Falha ou pico de um não derruba o outro. O marketplace aceita lojas que não usam o Gestão. O conector serve de modelo para outros ERPs | Duplica alguns conceitos (catálogo, pedido); exige sincronização |
| Serviço compartilhado de catálogo e pedidos | Uma fonte de catálogo | Complexidade distribuída cedo demais para um time pequeno |

## Decisão
**Repositório, banco, identidade e deploy separados.** Mesma stack e mesmas convenções (aproveita o conhecimento do time), mas **nenhuma referência de código** entre os dois. A integração é a API de Parceiros com OAuth por loja e webhooks assinados ([12](../12-integracao-mawi-gestao.md)). O MAWI Gestão é o primeiro integrador, implementado como um canal de venda no repositório dele.

## Consequências
- Teste de arquitetura impede referência a `Mawi.Modules.*` (Gestão) no marketplace.
- Building blocks podem ser **copiados** do Gestão no início (Outbox, idempotência, resultado). Se a divergência incomodar, extrair um pacote NuGet interno versionado (decisão futura, não agora).
- Conta do lojista é separada nos dois produtos; o vínculo é o OAuth. SSO entre os produtos fica para depois.
- Lojas sem sistema operam pelo MAWI Parceiro, que precisa ser bom o bastante sozinho.
