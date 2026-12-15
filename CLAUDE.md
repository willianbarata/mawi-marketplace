# MAWI Marketplace — classificados, lojas e delivery locais

Projeto guiado por **Spec-Driven Development**. A fonte da verdade é a pasta `docs/`. Comece por `docs/README.md`.

## Regras para qualquer implementação
1. Não implemente nada sem spec com status **Aprovada** (`docs/templates/spec-funcionalidade.md`, specs em `docs/specs/`).
2. Siga a ordem e os IDs de `docs/90-roadmap-checklists.md`; marque `[x]` ao concluir.
3. Cada critério de aceite `CA-*` vira pelo menos um teste com o ID no nome.
4. Arquitetura: monólito modular, DDD, Clean Architecture por módulo (`docs/10-arquitetura.md`). Um módulo só referencia `Contracts` de outro.
5. **Não é white label nem multi-tenant.** É uma plataforma única com muitos vendedores. Todo recurso de vendedor tem dono (`seller_id`) e toda consulta é autorizada pelo dono. Todo endpoint de vendedor entra na suíte de **isolamento entre vendedores**.
6. **Independente do MAWI Gestão** (`../Ecommerce`): nada de referência a projeto, banco ou pacote de lá. A integração é só pela API de Parceiros e por webhooks (`docs/12`).
7. Regras regulatórias de `docs/03` (farmácia, gás, bebidas, itens proibidos, CDC, LGPD) são critérios de aceite, não sugestões.
8. Código em inglês; textos de tela em pt-BR via i18n.
9. Web e app mobile-first; componentes compartilhados em `packages/ui` (web) e `packages/ui-native` (app) com os mesmos tokens de design.
10. Sem dependências com licença comercial ou restritiva (MediatR, AutoMapper, MassTransit v9+, FluentAssertions v8+, QuestPDF).
11. Se a implementação divergir da spec, atualize a spec (com histórico) ou corrija o código.

## Stack
.NET 10 (por ora net9.0: só o SDK 9 está instalado, mesmo caso do ADR-007 do MAWI Gestão) · ASP.NET Core Minimal APIs · EF Core + Npgsql · PostgreSQL 17 + PostGIS · Redis · SignalR · motor de busca (ADR-003) · Next.js (App Router) · React 19 · TypeScript · React Native + Expo SDK 58 (ADR-002) · TanStack Query · React Hook Form + Zod · pnpm + Turborepo · xUnit + Testcontainers · Vitest + Playwright + Maestro.
