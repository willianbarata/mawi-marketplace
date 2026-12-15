# 31 — Lojas (marketplace)

Status: Rascunho v0.1 · 2026-12-14

**Objetivo:** as lojas da cidade vendem pelo MAWI com carrinho, pagamento no app e entrega no mesmo dia ou retirada.

## 1. Loja
- Página pública: logo, capa, descrição, endereço, horário, reputação, políticas (troca, entrega), dados legais (Decreto 7.962/2013).
- Categorias de loja: moda, calçados, eletrônicos, casa e construção, autopeças, papelaria, brinquedos, esportes, beleza, pet, presentes etc. (dado de `taxonomy`).
- Modos de atendimento: entrega da loja, entrega da rede MAWI, retirada na loja; por produto e por área.

## 2. Catálogo (`catalog`)
- Produto com variações (tamanho, cor), fotos, descrição, atributos da categoria, código de barras, peso e dimensões (para a entrega), preço e preço promocional com vigência, estoque por variação.
- Cadastro por app (foto + IA sugere título, categoria e atributos), portal web, planilha, ou integração (12).
- RN-MKT-01: Produto sem estoque fica visível como "esgotado" (opção "avise-me"), nunca vendável.
- RN-MKT-02: Preço promocional exige o preço "de" praticado nos últimos 30 dias (evita promoção falsa).
- RN-MKT-03: Produto de categoria regulada segue o 20.2 (licença) e o 03.

## 3. Carrinho e checkout (`ordering`)
- Carrinho único com itens de **várias lojas**, agrupados por loja, cada grupo com a própria opção de entrega ou retirada e o próprio frete.
- Um pagamento (`Checkout`) gera **um pedido por loja** (`Order`).
- Reserva de estoque ao pagar; liberação se o pagamento expirar (Pix: 15 min).
- Cupons da loja (pagos pela loja) e cupons MAWI (pagos pela plataforma, RN-BIZ-02).

Regras:
- RN-MKT-04: Se uma das lojas recusar o pedido, só aquele pedido é estornado; os outros seguem.
- RN-MKT-05: A loja tem um prazo para aceitar (parâmetro; padrão de 2 h em horário comercial); sem aceite, o pedido é cancelado e estornado automaticamente.
- RN-MKT-06: Frete grátis e cashback do clube MAWI+ são aplicados por grupo de loja.

## 4. Estados do pedido
```
Pago → Aceito → Em separação → Pronto para retirada / Saiu para entrega → Entregue → Concluído
   └→ Recusado (estorno)   └→ Cancelado (estorno conforme quem cancelou)
Entregue → Devolução solicitada → Devolução aprovada → Item devolvido → Reembolsado
```

## 5. Trocas e devoluções
- Arrependimento em até 7 dias do recebimento (CDC art. 49): reembolso integral, frete de devolução por conta da loja (RN-MKT-07).
- Defeito: fluxo de troca ou reembolso conforme o CDC, com mediação do suporte.
- A devolução pode ser na loja (retirada pelo cliente) ou com coleta pela rede MAWI (fase futura).

Critérios:
- CA-MKT-01: **Dado** um carrinho com 2 lojas, **quando** o pagamento é confirmado, **então** existem 2 pedidos, cada loja vê só o seu e recebe a notificação.
- CA-MKT-02: **Dado** a loja A recusa e a loja B aceita, **então** apenas o valor da loja A é estornado ao consumidor.
- CA-MKT-03: **Dado** um pedido entregue há 5 dias, **quando** o consumidor pede arrependimento, **então** a devolução é aprovada automaticamente e o reembolso sai após a confirmação do recebimento pela loja (ou 7 dias sem resposta).
- CA-MKT-04: **Dado** um pedido não aceito no prazo, **então** ele é cancelado, estornado e conta no indicador de cancelamento da loja.
