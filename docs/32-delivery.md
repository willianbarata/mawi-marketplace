# 32 — Entrega (delivery sob demanda)

Status: Rascunho v0.1 · 2026-12-14

**Objetivo:** pedir o que a cidade vende e receber em minutos, com acompanhamento em tempo real.

## 1. Sub-verticais
| Sub-vertical | Particularidades | Regras próprias |
|---|---|---|
| **Restaurantes e lanches** | Complementos (mín./máx.), tamanhos, pizza meio a meio, observações, tempo de preparo | RN-DLV-* |
| **Mercado e hortifrúti** | Itens por peso (valor estimado e ajustado), **substituição** de itens em falta, lista grande | RN-GRC-* |
| **Farmácia** | Receita, itens isentos de prescrição, farmacêutico | RN-PHA-* (03 §5.1) |
| **Água e gás** | Troca de vasilhame, revenda autorizada, recompra recorrente, entregador da revenda | RN-GAS-* (03 §5.2, 5.4) |
| **Bebidas** | Idade mínima, gelada/natural, horário municipal | RN-ALC-* (03 §5.3) |
| **Pet** | Ração por peso, farmácia veterinária (regras próprias, fase futura) | |
| **Conveniência, flores, presentes** | Entrega agendada, mensagem no cartão | |

## 2. Loja de delivery
- Horários por dia, pausa rápida ("parar de receber por 30 min"), tempo de preparo, pedido mínimo, área e taxa (20.3), modos de entrega (própria, rede MAWI, retirada).
- Cardápio com categorias, itens, complementos e disponibilidade por horário; pausa de item esgotado em um toque.

## 3. Pedido em tempo real
```
Pago/na entrega → Aguardando aceite → Aceito → Em preparo → Pronto → Saiu para entrega → Entregue
       └→ Recusado/expirado (estorno)                    └→ Cancelado (regras de quem paga)
```

Regras gerais:
- RN-DLV-01: A loja tem **8 minutos** para aceitar (parâmetro por cidade); sem aceite, o pedido é cancelado, estornado e a loja pode ser pausada após N ocorrências no dia.
- RN-DLV-02: Pedido novo toca som contínuo no MAWI Parceiro até o aceite e envia push de alta prioridade.
- RN-DLV-03: O consumidor cancela sem custo até o aceite; depois do aceite, só com aprovação da loja ou por atraso acima do prometido.
- RN-DLV-04: O tempo prometido = preparo + deslocamento estimado + folga; atraso acima de X min gera cupom automático (custeio configurável entre loja e MAWI).
- RN-DLV-05: Complementos validados e precificados no **servidor** (mín./máx., preço por tamanho).
- RN-DLV-06: Item esgotado após o pedido: a loja sugere substituição ou remove com estorno parcial; o consumidor aprova no app em até 5 min, senão vale a remoção.
- RN-DLV-07: Entrega com **código de confirmação** de 4 dígitos para pedidos acima de um valor, e sempre em bebida alcoólica e farmácia.
- RN-DLV-08: Bebida alcoólica: conta com 18+ declarados; na entrega, o entregador confirma o documento; se não houver, o item **não é entregue** e volta para a loja (estorno do item, taxa de entrega não reembolsada).

Mercado:
- RN-GRC-01: Item por peso cobra uma **pré-autorização** do valor estimado + margem (ex.: 15%); o valor final é capturado após a separação.
- RN-GRC-02: Preferência de substituição por item: "substituir por similar", "me ligue/chat", "não substituir".

Farmácia:
- RN-PHA-01: Só loja L2 de farmácia (20.2).
- RN-PHA-02: Medicamentos controlados não podem ser cadastrados (a lista vem do `taxonomy`, por princípio ativo).
- RN-PHA-03: Item com prescrição exige foto da receita; o farmacêutico aprova ou recusa antes do aceite; a recusa estorna o item.
- RN-PHA-04: Sem cupom do MAWI e sem cashback em medicamentos (evita estímulo ao consumo) ⚖️.
- RN-PHA-05: Fotos de receita são dado sensível: visíveis só ao farmacêutico da loja, apagadas 90 dias após a entrega (ou prazo legal ⚖️).

Água e gás:
- RN-GAS-01: Só loja L2 de gás (revenda autorizada pela ANP) vende GLP.
- RN-GAS-02: Botijão: opção "tenho vasilhame para troca" (padrão) ou "comprar vasilhame"; o entregador confirma a troca no app.
- RN-GAS-03: Entrega de GLP **só pelo entregador da revenda** no MVP (sem a rede MAWI).
- RN-GAS-04: Lembrete de recompra calculado pelo intervalo médio dos pedidos do cliente; recompra em um toque.
- RN-GAS-05: Preço por região de entrega pode variar (taxa por zona); o preço mostrado já inclui a entrega quando a loja escolhe "preço entregue".

Critérios:
- CA-DLV-01: **Dado** um pedido pago, **quando** a loja não aceita em 8 min, **então** o pedido é cancelado, o estorno é pedido ao PSP e o consumidor é avisado.
- CA-DLV-02: **Dado** uma pizza com 3 sabores numa pizza que aceita 2, **quando** o checkout é enviado, **então** a API recusa com `delivery.invalid_options`.
- CA-DLV-03: **Dado** um pedido com cerveja, **quando** o entregador marca "sem documento", **então** o item é estornado e o pedido é concluído sem ele.
- CA-PHA-01: **Dado** um remédio que exige receita, **quando** o consumidor tenta pagar sem a foto, **então** o checkout é bloqueado.
- CA-GAS-01: **Dado** uma loja de gás sem autorização da ANP válida, **então** os itens de GLP não aparecem na busca.
- CA-GRC-01: **Dado** 1 kg de tomate estimado em R$ 8 e separado 1,2 kg a R$ 9,60, **então** a captura é de R$ 9,60 dentro da pré-autorização.

## 4. Descoberta
Home por cidade com: categorias (sub-verticais), "perto de você", "mais pedidos", promoções, recompra (gás, água), lojas do clube MAWI+. Busca por prato, produto ou loja. Filtros: entrega grátis, tempo, avaliação, aberto agora, aceita pagamento na entrega.
