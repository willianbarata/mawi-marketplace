# 50 — Frontend web e mobile

Status: Rascunho v0.1 · 2026-12-14

## 1. Aplicações
| App | Tecnologia | Público | Telas principais |
|---|---|---|---|
| **MAWI** (app) | Expo (iOS e Android) | Consumidor e vendedor PF | Home por vertical (Desapega, Lojas, Entrega), busca, anúncio, loja, cardápio, carrinho, checkout, acompanhamento, chat, anunciar, meus anúncios, pedidos, carteira, clube, perfil |
| **Site MAWI** | Next.js (App Router, SSR) | Visitante e consumidor | Páginas indexáveis (anúncio, categoria + cidade, loja, cardápio), busca, compra, "Venda no MAWI", ajuda |
| **MAWI Parceiro** (app) | Expo | Equipe da loja | Pedidos em tempo real (som), abrir/fechar/pausar, cardápio rápido (esgotar item), entregadores próprios, extrato, chat do pedido |
| **MAWI Parceiro** (portal) | Next.js | Dono e gerente | Catálogo completo, importação, áreas de entrega no mapa, horários, cupons, relatórios, financeiro, equipe, integrações (12), programa de divulgação |
| **MAWI Entregador** | Expo | Entregador | Disponível/indisponível, oferta, navegação, coleta, entrega, ganhos, saque, documentos |
| **Backoffice** | Next.js | Operador MAWI | Moderação, denúncias, verificação de lojas, disputas, suporte, cidades e taxas, categorias, campanhas, financeiro |

## 2. Navegação do app MAWI
Barra inferior: **Início** · **Buscar** · **Anunciar** (+) · **Pedidos** · **Conta**.
A Início tem abas no topo: **Entrega** · **Lojas** · **Desapega** (a última aba usada fica lembrada). A cidade e o endereço ficam no cabeçalho.

## 3. Design system
- Tokens compartilhados (`packages/tokens`): cores da marca MAWI, tipografia, espaçamento, raios, sombras, modo escuro.
- Web: MUI temado pelos tokens (`packages/ui`). Mobile: componentes próprios (`packages/ui-native`) com os mesmos tokens.
- Componentes-chave: `ListingCard`, `ProductCard`, `StoreCard`, `PriceTag` (centavos → BRL), `DistanceBadge`, `OptionGroupPicker` (complementos), `CartGroup` (por loja), `OrderTimeline`, `LiveMap`, `ChatThread`, `CodeInput` (código de entrega), `PhotoPicker` (câmera + galeria + recorte), `CategoryAttributeForm` (formulário dinâmico pelos atributos da categoria).
- Acessibilidade: contraste AA, alvos de toque ≥ 44 px, leitores de tela (VoiceOver/TalkBack), textos dinâmicos.

## 4. SEO (site)
- URLs legíveis: `/{cidade}/{categoria}`, `/{cidade}/anuncio/{slug}-{codigo}`, `/{cidade}/loja/{slug}`.
- SSR + dados estruturados (`Product`, `Offer`, `LocalBusiness`, `Restaurant`, `BreadcrumbList`), sitemap por cidade, Open Graph com a foto.
- Anúncio vendido ou expirado: página continua com "vendido" e sugestões por 30 dias, depois 410.
- Meta: Core Web Vitals "bom" no celular para anúncio, categoria e loja.

## 5. Mobile: requisitos técnicos
- **Expo** com builds EAS, atualização OTA para correções de JS, deep links (`mawi://` e universal links do site).
- Push (Expo Notifications) com categorias e ações (aceitar pedido no Parceiro).
- **Entregador:** localização em segundo plano só em corrida (permissão "durante o uso" + "sempre" explicada), economia de bateria.
- **Parceiro:** som contínuo para pedido novo mesmo com o app em segundo plano (notificação com som personalizado) e modo "tela sempre ligada" no balcão; impressão por Bluetooth ESC/POS (fase futura).
- Câmera e galeria com compressão no aparelho antes do envio.
- Offline: leitura do último estado (pedidos, conversas); ações enfileiradas com idempotência.

## 6. Estados obrigatórios em toda tela
Carregando (skeleton), vazio (com ação), erro (com tentar de novo), sem conexão, sem permissão; cidade não atendida ("avise-me quando chegar").
