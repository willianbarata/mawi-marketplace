# 12 — Integração com o MAWI Gestão e outros sistemas

Status: Rascunho v0.1 · 2026-12-14

## 1. Princípio
O marketplace funciona **sozinho**: a loja opera tudo pelo MAWI Parceiro. A integração serve a quem já usa um sistema de gestão e não quer redigitar catálogo, preço e estoque, nem atender pedidos em duas telas.

O **MAWI Gestão é o primeiro integrador**, usando a mesma **API de Parceiros** aberta a qualquer ERP ou PDV. Não existe atalho privado entre os dois produtos (ADR-001).

## 2. API de Parceiros
- **Aplicações** cadastradas no portal de desenvolvedores, com `client_id` e segredo.
- **Vínculo com a loja por OAuth 2.0** (authorization code + PKCE): o dono da loja autoriza a aplicação com escopos. O token é por loja.
- **Escopos:** `catalog:read`, `catalog:write`, `stock:write`, `orders:read`, `orders:write` (aceitar, recusar, avançar status), `store:write` (abrir, fechar, pausar), `finance:read`.
- **Webhooks** assinados com HMAC-SHA256 (`X-Mawi-Signature`, carimbo de tempo contra replay), reenvio com recuo exponencial por 24 h, e painel de entregas no portal.
- **Limites** por aplicação e por loja; idempotência obrigatória em escrita.
- Versão no caminho (`/api/v1/partners/...`), com depreciação anunciada com 6 meses de antecedência.

### Eventos de webhook
| Evento | Quando |
|---|---|
| `order.created` | Pedido pago (ou com pagamento na entrega) chegou para a loja |
| `order.cancelled` | Cancelado pelo cliente, pela loja ou pelo MAWI |
| `order.status_changed` | Qualquer mudança de status (inclui a entrega) |
| `delivery.courier_assigned` / `delivery.picked_up` / `delivery.delivered` | Etapas da entrega pela rede MAWI |
| `return.requested` | Pedido de devolução ou arrependimento |
| `payout.paid` | Repasse feito |
| `store.paused` | Loja pausada pelo MAWI (por atraso ou cancelamentos) |

## 3. Conector MAWI Gestão
Implementado **no repositório do MAWI Gestão** (um adaptador de canal, como os outros canais de venda de lá), consumindo esta API.

| Fluxo | Direção | Como |
|---|---|---|
| Vincular a loja | Gestão → Marketplace | Botão "Vender no MAWI" no painel do Gestão abre o OAuth; a loja escolhe quais unidades e categorias publicar |
| Catálogo | Gestão → Marketplace | Itens marcados para o canal "MAWI Marketplace" são enviados (criação, alteração, preço, foto, complementos) via `catalog:write`; o mapeamento de categoria é feito uma vez |
| Estoque | Gestão → Marketplace | Cada movimentação relevante envia o saldo disponível (com margem de segurança configurável) |
| Pedidos | Marketplace → Gestão | `order.created` vira um pedido no canal "MAWI" do Gestão, entra no painel de pedidos, no KDS e na fila de impressão; o aceite e o avanço de status voltam pela API |
| Fiscal | no Gestão | A NFC-e/NF-e da venda é emitida pelo Gestão como em qualquer canal; a chave pode ser enviada ao pedido do marketplace |
| Financeiro | Marketplace → Gestão | Extrato por pedido (bruto, comissão, líquido) e repasses para a conciliação do Gestão |
| Horário e pausa | Gestão → Marketplace | Abrir, fechar e pausar a loja pelo painel do Gestão |

Regras:
- **RN-INT-01:** Com integração ativa, o catálogo da loja fica **somente leitura** no MAWI Parceiro para os campos que o integrador controla (fonte única da verdade).
- **RN-INT-02:** Se o integrador ficar fora do ar e um pedido não for aceito no prazo, o pedido aparece também no MAWI Parceiro para aceite manual (a loja não perde venda).
- **RN-INT-03:** Desvincular a aplicação revoga os tokens na hora e para os webhooks; o catálogo permanece no marketplace.

## 4. Outros integradores (futuro)
ERPs e PDVs de mercado podem usar a mesma API. Prioridade por demanda dos lojistas da cidade.
