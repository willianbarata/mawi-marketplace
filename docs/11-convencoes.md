# 11 — Convenções

Status: Rascunho v0.1 · 2026-12-14

Valem as mesmas convenções do MAWI Gestão (`../Ecommerce/docs/11-convencoes.md`) para C#, TypeScript, Git (Conventional Commits), API REST (`/api/v1`, `problem+json`, idempotência por `Idempotency-Key`) e banco (`snake_case`, uma migração por mudança). Abaixo, só as diferenças e o glossário próprio.

## 1. Diferenças em relação ao MAWI Gestão
| Tema | MAWI Gestão | MAWI Marketplace |
|---|---|---|
| Isolamento | `tenant_id` + RLS | `seller_id`/`customer_id`/`courier_id` + autorização por dono |
| Namespace .NET | `Mawi.*` | `Mawi.Market.*` (evita colisão de pacotes se um dia forem publicados) |
| Pacotes npm | `@mawi/*` | `@mawi-market/*` |
| Rotas públicas | `/api/v1/public/*` | `/api/v1/public/*` (busca, anúncio, loja, cardápio) |
| Rotas por ator | — | `/api/v1/me/*` (consumidor), `/api/v1/seller/*` (vendedor/loja), `/api/v1/courier/*`, `/api/v1/admin/*`, `/api/v1/partners/*` (integradores) |
| Dinheiro | conforme o `docs/11` de lá | **centavos em `bigint`** (`amount_cents`) |
| IDs públicos | GUID | GUID interno + **código curto** legível para pedidos (`MW-7K3Q9`) e anúncios |

## 2. Prefixos de regras e critérios
| Prefixo | Área |
|---|---|
| `BIZ` | Modelo de negócio e taxas |
| `IDN` | Identidade |
| `SEL` | Vendedores e verificação |
| `GEO` | Cidades, endereços, áreas |
| `CLS` | Desapega (classificados) |
| `MKT` | Lojas (marketplace) |
| `DLV` | Entrega (delivery) |
| `PHA` / `GAS` / `ALC` | Regras específicas de farmácia, gás e bebidas alcoólicas |
| `LOG` | Logística e entregadores |
| `PAY` / `WAL` | Pagamentos e carteira |
| `BEN` | Benefícios |
| `TNS` | Confiança e segurança (trust & safety) |
| `REV` | Avaliações |
| `SUP` | Suporte e disputas |
| `FIN` | Financeiro |
| `GRW` | Programa de divulgação e crescimento |
| `INT` | Integrações e API de Parceiros |

## 3. Glossário PT → EN
| Português | Código |
|---|---|
| Anúncio (Desapega) | `Listing` |
| Loja | `Store` |
| Vendedor (PF ou loja) | `Seller` |
| Consumidor / comprador | `Customer` / `Buyer` |
| Entregador | `Courier` |
| Pedido pai (checkout) | `Checkout` |
| Pedido da loja | `Order` |
| Entrega | `Delivery` |
| Oferta de entrega ao entregador | `DeliveryOffer` |
| Pagamento protegido | `ProtectedPurchase` (custódia: `Escrow`) |
| Repasse | `Payout` |
| Carteira | `Wallet` |
| Destaque | `Boost` |
| Denúncia | `Report` |
| Disputa | `Dispute` |
| Área de entrega | `DeliveryArea` |
| Cidade atendida | `ServiceCity` |
| Troca de vasilhame | `ContainerExchange` |
| Receita médica | `Prescription` |
