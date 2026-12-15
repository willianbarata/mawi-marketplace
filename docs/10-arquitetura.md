# 10 — Arquitetura

Status: Rascunho v0.1 · 2026-12-14

## 1. Princípios
| # | Princípio | Por quê |
|---|---|---|
| A1 | **Monólito modular** com DDD e Clean Architecture por módulo, como no MAWI Gestão | Time pequeno, deploy único, fronteiras claras para extrair serviços depois |
| A2 | **Plataforma única, muitos vendedores** — não multi-tenant | Um consumidor compra de várias lojas num carrinho; a busca cruza todas as lojas |
| A3 | **Posse explícita:** todo recurso de vendedor tem `seller_id`; a autorização compara o dono em toda consulta e comando | Isolamento entre vendedores com suíte de testes própria (60) |
| A4 | **Geografia é dado de primeira classe** (PostGIS): cidade, zona, raio, polígono e distância em toda busca | O produto é local |
| A5 | **Tempo real** para pedido, chat e entregador (SignalR + push) | Delivery sem tempo real não compete |
| A6 | **Integrações atrás de portas** (PSP, mapas, push, WhatsApp, fiscal, Instagram, busca) | Trocar fornecedor sem tocar no domínio |
| A7 | **Eventos de integração com Outbox** entre módulos e para webhooks de parceiros | Consistência sem transação distribuída |
| A8 | **Independente do MAWI Gestão** (ADR-001): nada compartilhado em tempo de execução | Produtos com ciclos, escalas e riscos diferentes |

## 2. Visão de contexto
```
 Consumidor ─┐            ┌─ App MAWI (Expo) ─────────┐
 Vendedor PF ┤            ├─ Site MAWI (Next.js, SEO) ┤
 Loja ───────┼── usa ───► ├─ MAWI Parceiro (Expo + web)├──► API MAWI (.NET 10) ──► PostgreSQL+PostGIS
 Entregador ─┤            ├─ MAWI Entregador (Expo)    ┤        │  Worker           Redis
 Operador ───┘            └─ Backoffice (Next.js) ─────┘        │  SignalR          Motor de busca
                                                                │                   Armazenamento S3
 Externos: PSP (split/custódia) · Mapas e rotas · Push (FCM/APNs) · WhatsApp · E-mail/SMS · Provedor fiscal (NFS-e da comissão)
           Instagram Graph API (35) · API de Parceiros ◄── MAWI Gestão, ERPs, PDVs (12)
```

## 3. Módulos (bounded contexts)

| Módulo | Schema | Responsabilidade | Doc |
|---|---|---|---|
| `identity` | `identity` | Conta única (telefone + OTP, e-mail, Google/Apple), perfis (consumidor, vendedor, entregador, equipe de loja, operador), sessões, dispositivos | 20 |
| `sellers` | `sellers` | Vendedor PF e loja: cadastro, verificação (KYC), documentos e licenças por categoria, equipe e papéis, contrato e plano | 20 |
| `geo` | `geo` | Cidades atendidas, zonas, endereços, geocodificação, áreas de entrega, cálculo de distância e rota | 20, 33 |
| `taxonomy` | `taxonomy` | Árvore de categorias por vertical, atributos por categoria, regras de categoria (proibido, exige licença, exige idade) | 30 |
| `listings` | `listings` | Anúncios do Desapega: rascunho, publicação, renovação, expiração, vendido | 30 |
| `catalog` | `catalog` | Produtos das lojas: variações, complementos, preço, estoque, disponibilidade por horário | 31, 32 |
| `search` | — (índice externo) | Indexação e busca com facetas, distância e relevância (ADR-003) | 30, 31 |
| `chat` | `chat` | Conversas comprador-vendedor e pedido-loja-entregador, moderação de mensagem | 30 |
| `ordering` | `ordering` | Carrinho com várias lojas, checkout, pedido pai e subpedidos por loja, máquina de estados, cancelamento, devolução | 31, 32 |
| `payments` | `payments` | Cobranças, split, custódia, estornos, subcontas, webhooks do PSP, repasses | 20 |
| `wallet` | `wallet` | Carteira MAWI do consumidor (cashback, créditos de reembolso) e do entregador (ganhos) | 20, 34 |
| `delivery` | `delivery` | Cotação de frete, despacho, ofertas aos entregadores, rastreio, prova de entrega | 33 |
| `couriers` | `couriers` | Cadastro e documentos do entregador, disponibilidade, ganhos, avaliação | 33 |
| `promotions` | `promotions` | Cupons, cashback, campanhas, clube MAWI+, indicação | 34 |
| `ads` | `ads` | Destaques do Desapega, plano profissional e (depois) patrocinados | 30, 02 |
| `reviews` | `reviews` | Avaliações e reputação de lojas, vendedores, compradores e entregadores | 20 |
| `trust` | `trust` | Moderação, denúncias, antifraude, lista de itens proibidos, bloqueios, verificações | 20 |
| `support` | `support` | Chamados, disputas, mediação, reembolsos manuais | 20 |
| `finance` | `finance` | Extrato por pedido, comissões, relatório mensal e NFS-e da comissão, conciliação com o PSP | 20 |
| `notifications` | `notifications` | Push, WhatsApp, e-mail, SMS, preferências e consentimentos | 20 |
| `growth` | `growth` | Programa de divulgação no Instagram (35), indicações, campanhas de aquisição | 35 |
| `partners` | `partners` | API de Parceiros: aplicações, OAuth, escopos, webhooks, conector MAWI Gestão | 12 |
| `audit` | `audit` | Trilha de auditoria imutável e registros de acesso (Marco Civil) | 03 |

Regra de dependência: igual ao MAWI Gestão (Domain ← Application ← Infrastructure; entre módulos só `Contracts` e eventos).

## 4. Dados
- **PostgreSQL 17 + PostGIS**, um banco, um schema por módulo.
- Posse: `seller_id` (loja ou vendedor PF), `customer_id`, `courier_id`. Filtro global do EF por usuário autenticado **e** verificação no handler. Testes de isolamento obrigatórios (60).
- **Dinheiro em centavos** (`bigint`) e moeda BRL; nunca `float`.
- Geografia: `geography(Point, 4326)` para endereços e lojas; `geography(Polygon)` para áreas de entrega; índices GiST.
- Particionamento por mês para tabelas grandes: mensagens do chat, eventos de rastreio, registros de acesso.
- Pedido guarda **cópia congelada** de preço, taxas, regra de comissão e endereço (RN-BIZ-01).

## 5. Busca (ADR-003)
Motor de busca dedicado, alimentado por eventos (`ListingPublished`, `ProductChanged`, `StoreOpened`...) via Outbox. Precisa de: tolerância a erros de digitação, facetas por atributo da categoria, filtro por distância e polígono, ordenação por relevância + distância + reputação + destaque pago. O PostgreSQL continua como fonte da verdade; o índice pode ser reconstruído.

## 6. Tempo real
- **SignalR** (backplane Redis) com grupos por pedido, por loja e por conversa.
- **Push** (Expo Notifications → FCM/APNs) para quando o app está fechado; o pedido novo na loja usa push de alta prioridade + som.
- Posição do entregador: envio a cada 5–10 s em corrida, gravação amostrada (1 a cada 30 s) e transmissão ao consumidor do pedido. Fora de corrida, **não** rastrear.

## 7. Apps (ADR-002)
Monorepo pnpm + Turborepo:
```
apps/
  web/          Next.js — site público (SEO: anúncios, lojas, cardápios) + conta do consumidor
  partner-web/  Next.js — portal da loja (catálogo, pedidos, financeiro, relatórios)
  backoffice/   Next.js — operação MAWI (moderação, suporte, financeiro, cidades)
  mobile/       Expo — app MAWI (consumidor e vendedor PF)
  partner/      Expo — MAWI Parceiro (pedidos em tempo real, cardápio rápido, impressão)
  courier/      Expo — MAWI Entregador (GPS em segundo plano, ofertas, navegação)
packages/
  api-client/   cliente gerado do OpenAPI (web e mobile)
  domain-ts/    schemas Zod, formatação, regras puras compartilhadas
  i18n/         textos pt-BR
  ui/           componentes web (MUI)
  ui-native/    componentes mobile (mesmos tokens de design)
  tokens/       cores, tipografia, espaçamento
backend/        .NET 10 (mesma organização do MAWI Gestão)
infra/          docker-compose, IaC
```

## 8. Segurança
- Login sem senha por **OTP no telefone** (WhatsApp ou SMS), com limite por número e por IP; Google e Apple como alternativa. Equipe da loja e operadores: 2FA obrigatório.
- Antifraude no checkout (dispositivo, velocidade, cartão novo + pedido alto, endereço novo) e no Desapega (20 §confiança).
- Registros de acesso por 6 meses (Marco Civil) no módulo `audit`.
- Webhooks do PSP e de parceiros sempre verificados (assinatura ou token + consulta).
- Imagens: remoção de metadados EXIF (localização) antes de publicar.

## 9. Infraestrutura
Mesma escolha do MAWI Gestão quando o ADR-003 de lá for aceito (região São Paulo, banco gerenciado com PITR, S3, Redis), em **contas e bancos separados**. O PostgreSQL gerenciado precisa oferecer PostGIS.
