# 33 — Logística e entregadores

Status: Rascunho v0.1 · 2026-12-14

## 1. Modos de entrega
| Modo | Quem entrega | Quem recebe a taxa | Quando usar |
|---|---|---|---|
| **Própria da loja** | Entregador da loja (cadastrado como entregador próprio no MAWI Parceiro) | Loja | MVP; gás e água sempre |
| **Rede MAWI** | Entregador autônomo cadastrado na plataforma | Entregador (split) + margem MAWI | Quando houver densidade na cidade (F5) |
| **Retirada** | — | — | Sempre disponível se a loja permitir |
| Transportadora / Correios | — | — | Fora do escopo (local primeiro) |

## 2. Cotação de frete
- Distância por rota (não linha reta), com o provedor de mapas (ADR-004), com cache por par de zonas.
- Taxa = base + por km + adicional por horário (pico, chuva, madrugada) + adicional por volume (Lojas: peso/dimensão).
- Loja define a própria tabela no modo próprio; na rede MAWI, a tabela é da cidade.

## 3. Despacho (rede MAWI)
- Oferta ao entregador mais adequado (distância até a loja, avaliação, veículo compatível), com tempo para aceitar (30 s), depois o próximo.
- Agrupamento de pedidos da mesma loja com destinos próximos (fase futura).
- Chamada pela loja quando o pedido estiver quase pronto (tempo de preparo − tempo até a loja).

Regras:
- RN-LOG-01: A oferta mostra **antes do aceite**: coleta, bairro de destino, distância total e valor a receber (03 §6).
- RN-LOG-02: Recusar oferta não gera punição automática; a taxa de aceite só influencia a ordem das próximas ofertas, com regra pública.
- RN-LOG-03: Coleta confirmada pelo código do pedido; entrega pelo código do cliente (RN-DLV-07) ou foto no local.
- RN-LOG-04: Rastreamento só durante a corrida (10 §6). O endereço do cliente some do app do entregador após a entrega.
- RN-LOG-05: Sem entregador em X minutos: a loja é avisada e pode entregar com entregador próprio, ou o pedido é cancelado com estorno sem custo para a loja.
- RN-LOG-06: Ganhos do entregador vão para a carteira e podem ser sacados por Pix para a conta do próprio CPF.

## 4. Entregador (`couriers`)
- Cadastro: CPF, selfie, CNH (moto/carro) ou declaração (bicicleta/a pé), documento do veículo, antecedentes ⚖️, conta de recebimento (subconta).
- Veículos: a pé, bicicleta, moto, carro (para volumes grandes).
- Indicadores: entregas, avaliação, atrasos, cancelamentos após aceite.
- RN-LOG-07: Documento vencido suspende o entregador até a atualização.

Critérios:
- CA-LOG-01: **Dado** uma oferta recusada, **quando** a próxima oferta é calculada, **então** o entregador continua elegível e nenhuma penalidade é gravada.
- CA-LOG-02: **Dado** a entrega concluída, **quando** o entregador abre o histórico, **então** vê o bairro, mas não o endereço completo nem o telefone do cliente.
- CA-LOG-03: **Dado** um código de entrega incorreto 3 vezes, **então** o app exige a foto e o contato com o suporte.
