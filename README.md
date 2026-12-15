# MAWI Marketplace

Marketplace **local** (por cidade e região) que junta três negócios num só app:

| Vertical | Inspiração | O que é |
|---|---|---|
| **Desapega** (classificados) | OLX | Pessoas e lojas anunciam produtos e serviços por categoria. Contato pelo chat; compra com pagamento protegido opcional |
| **Lojas** (marketplace) | Mercado Livre | Lojas locais vendem com carrinho, pagamento no app e entrega ou retirada |
| **Entrega** (delivery sob demanda) | iFood | Comida, farmácia, mercado, água e gás, bebidas, pet e conveniência, entregues em minutos |

Além das verticais, um programa de **benefícios** (cashback, cupons, clube de assinatura com frete grátis e indicação) e um **programa de divulgação** (lojista paga menos taxa ao divulgar o MAWI no Instagram).

É um **produto independente** do MAWI Gestão (o SaaS white label de gestão, em `../Ecommerce`): repositório, banco e contas próprios. A integração com o MAWI Gestão, ou com qualquer outro sistema, é opcional e passa pela API de Parceiros ([docs/12](docs/12-integracao-mawi-gestao.md)).

**Status:** especificação (Spec-Driven Development). Nenhum código ainda. Comece por [docs/README.md](docs/README.md).

## Rodando localmente
Pré-requisitos: Docker Desktop, .NET SDK 9, Node 22.13 ou mais novo (o Expo SDK 58 exige; pnpm via `npx -y pnpm@10.10.0`).

```powershell
docker compose -f infra/docker-compose.yml up -d --wait
dotnet run --project backend/src/Host/Mawi.Market.Api -- migrate
dotnet run --project backend/src/Host/Mawi.Market.Api -- seed-demo        # empresas, usuários e produtos fictícios
dotnet run --project backend/src/Host/Mawi.Market.Api --launch-profile api   # http://localhost:5180 (Scalar em /scalar)
npx -y pnpm@10.10.0 install
npx -y pnpm@10.10.0 dev                                                       # web :3100, parceiro :3101, backoffice :3102
```

- Login de demonstração (só Development, sem senha): escolha a conta no painel "Conta de demonstração" do Portal do Parceiro
  (exemplo da F0, módulo `_Template`). Contas: marina@, carlos@, jose@ (duas empresas) e ana@ (cliente) — todas `@demo.mawi.app`.
  O app MAWI Parceiro agora entra só pelo celular (abaixo).
- Login real por celular (código simulado, mostrado na tela em desenvolvimento): Portal do Parceiro (http://localhost:3101),
  onde você cadastra uma loja com qualquer CNPJ válido, e Backoffice (http://localhost:3102), com a operadora fictícia
  **(11) 90000-0001**, que aprova lojas e licenças, cuida das cidades e vê a trilha de auditoria; a segunda operadora financeira
  **(11) 90000-0003** (Helena, para aprovação em dupla alçada no financeiro); o jurídico fictício **(11) 90000-0002**
  consulta os registros de acesso (Marco Civil). CNPJ com raiz 11111111 simula "baixado"; 22222222, "não encontrado".
  Os lojistas demo também entram pelo celular e veem a loja real: Marina **(11) 90000-0011**, Carlos **0012**, José **0013**;
  Ana, cliente, **(11) 90000-0014** (app MAWI, "Meus endereços"). No app MAWI Parceiro, o lojista entra pelo celular,
  escolhe a loja e esgota/reativa itens.
- Cardápio (SPEC-CAT-001): a pizzaria, a revenda de água e gás e a lanchonete já vêm com cardápio publicado (aba **Cardápio**
  do Portal). Vitrine pública sem login: app MAWI em `/store/<slug>` (web: http://localhost:8082/store/pizzaria-forno-da-praca-11e001)
  e site em http://localhost:3100/lojas/pizzaria-forno-da-praca-11e001 (SSR indexável com SEO, JSON-LD, `/sitemap.xml`, `/robots.txt` e pedido completo pela web em `/entrar`, `/sacola` e `/pedidos`). Categorias e
  regras ficam no Backoffice, aba **Categorias** (operadora).
- Pedido completo (SPEC-ORD-001, PAY-001, DLV-001, SEL-002): a Ana pede no app MAWI (loja → Adicionar → sacola → endereço "Casa" →
  pagamento). Pix e cartão usam o **PSP simulado** (ADR-005 pendente): o botão "Simular pagamento (dev)" paga o Pix; no cartão,
  o token de teste aprova (há um botão que simula recusa). A Marina vê o pedido na aba **Pedidos** do Portal (ou no app MAWI Parceiro),
  com bipe, aceita, marca pronto e escolhe o entregador. O Bruno, entregador da pizzaria, **(11) 90000-0015**, entra no app
  MAWI Entregador (`pnpm --filter @mawi-market/courier dev`; na web, porta 8083), sai para entrega e conclui com o código que aparece
  para a Ana. Horários, feriados e pausa ficam na aba **Horários** do Portal; extrato, CSV e NFS-e na aba **Financeiro**; avaliações (e resposta pública) na aba **Avaliações**; chamados na aba **Suporte**; estorno, moderação de avaliações, financeiro (ajustes com dupla alçada, baixa de débitos, NFS-e e conciliação) e fila de suporte (SLA 48 h + reembolso auditado) no Backoffice.
  Com o pedido a caminho, o app MAWI mostra o entregador no mapa e o MAWI Entregador abre a rota no app de mapas; sem o código,
  a entrega só conclui com **foto + justificativa** (a loja vê a foto no Portal).
- Arquivos (S3, SeaweedFS do docker-compose na porta 9010, bucket `mawi-market` criado sozinho): fotos do cardápio (editor do item
  no Portal; a vitrine mostra a capa), documento das licenças (aba **Licenças**; o Backoffice vê na revisão) e foto de prova da
  entrega. Fotos do cardápio são públicas (`/api/v1/files/public/...`); documentos e provas só passam por rotas autorizadas.
- Mapas (SPEC-GEO-001): enquanto o ADR-004 não é aprovado, CEP, geocodificação e autocompletar são simulados e só conhecem a
  "Cidade Exemplo"/SP fictícia (CEPs 17010-100, 17010-200, 17010-300, 17020-100, 17030-100, 17040-100). As coordenadas
  de exemplo caem sobre Bauru (SP) no mapa real, só para ilustrar. O mapa usa os tiles do OpenStreetMap em desenvolvimento.
- Em desenvolvimento os limites de código por celular/IP são maiores (`appsettings.Development.json`) para as rodadas de E2E.
- Celular: celular e computador no mesmo Wi‑Fi; o app usa o IP do computador para falar com a API (porta 5180).
- Testes E2E: `pnpm --filter @mawi-market/e2e e2e` (Playwright, mobile e desktop; sobe também o app MAWI na web, porta 8082).
- Cliente da API: com a API no ar, `pnpm --filter @mawi-market/api-client openapi` e depois `generate`.
- Testes: `dotnet test backend/Mawi.Market.sln` (precisa do Docker) e `pnpm test`.
- Carga "sexta à noite" e rastreio (docs/60 §3): suba a API com o limite por IP desligado (todos os usuários virtuais saem do mesmo IP) e rode
  os scripts, que não têm dependências; `friday-night.mjs` mede navegação e checkout, e `tracking-load.mjs` mede 300 entregadores enviando posição a cada 5 s.
  ```powershell
  $env:Identity__MaxOtpPerIpPerHour='100000'; $env:RateLimit__PublicPerMinute='1000000'; $env:RateLimit__UserPerMinute='1000000'
  dotnet run --project backend/src/Host/Mawi.Market.Api --launch-profile api
  node e2e/load/friday-night.mjs
  node e2e/load/tracking-load.mjs
  ```
- Apps: `pnpm --filter @mawi-market/mobile dev` (e `partner`, `courier`) abre o Expo.
- Portas diferentes das do MAWI Gestão, para os dois rodarem juntos (Postgres 5434, Redis 6380, Mailpit 8026, Seq 5342).
