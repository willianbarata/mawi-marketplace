# 02 — Modelo de negócio e receitas

Status: Rascunho v0.1 · 2026-12-14

> Os percentuais abaixo são **parâmetros iniciais para simulação**, não preços aprovados. Tudo é configurável por cidade, vertical, categoria e plano (RN-BIZ-01). Os valores definitivos saem do estudo de preço da F0 (F0-PR-03), que compara as tabelas atuais dos concorrentes na cidade de lançamento.

## 1. Fontes de receita

| # | Receita | Quem paga | Vertical | Quando cobra | Parâmetro inicial |
|---|---|---|---|---|---|
| R1 | **Comissão por pedido** | Loja | Lojas, Entrega | Na confirmação do pagamento, retida no split | % do subtotal dos itens; menor quando a loja faz a própria entrega |
| R2 | **Taxa de processamento** | Loja | Lojas, Entrega, Desapega protegido | No split | Repasse do custo do PSP + margem pequena |
| R3 | **Taxa de entrega** | Consumidor | Entrega, Lojas | No checkout | Por distância e horário; parte vai ao entregador |
| R4 | **Taxa de serviço** | Consumidor | Entrega | No checkout, só em pedidos pequenos | Valor fixo abaixo de um mínimo |
| R5 | **Pagamento protegido** | Comprador ou vendedor (configurável) | Desapega | No pagamento | % com mínimo e máximo |
| R6 | **Destaques e impulsionamento** | Vendedor PF ou loja | Desapega | Na compra do destaque | Pacotes (subir anúncio, topo da categoria, vitrine da home) |
| R7 | **Plano Profissional** | Loja ou anunciante frequente | Desapega (veículos, imóveis, revendas) | Mensal | Limite de anúncios, painel de leads, selo profissional |
| R8 | **Clube MAWI+** | Consumidor | Todas | Mensal | Frete grátis acima de um mínimo, cashback extra, cupons exclusivos |
| R9 | **Anúncios patrocinados** | Loja | Lojas, Entrega | Por clique ou impressão | Fase futura (F9) |
| R10 | **Antecipação de recebíveis** | Loja | Lojas, Entrega | Quando a loja pede | Via PSP, com margem (fase futura) |

## 2. Regras de negócio
- **RN-BIZ-01:** Toda taxa é uma **regra de preço versionada** (vigência, cidade, vertical, categoria, plano da loja). Pedido grava a regra usada; mudar a tabela nunca altera pedido passado.
- **RN-BIZ-02:** A comissão incide sobre o subtotal dos itens **depois** dos descontos pagos pela loja e **antes** dos descontos pagos pelo MAWI (cupom MAWI não reduz a comissão da loja).
- **RN-BIZ-03:** Taxas da loja aparecem em **extrato por pedido** (bruto, comissão, processamento, descontos, ajustes, líquido) e no relatório mensal com a NFS-e da comissão (03 §tributos).
- **RN-BIZ-04:** Desconto do programa de divulgação (35) e de campanhas comerciais se acumulam até um **piso de comissão** configurável por cidade. Abaixo do piso, o desconto excedente é ignorado.
- **RN-BIZ-05:** Lojas novas na cidade podem ter **período promocional** de comissão (ex.: 60 dias), registrado no contrato aceito no onboarding.
- **RN-BIZ-06:** O Desapega entre pessoas físicas é **grátis** para anunciar (até o limite de anúncios ativos por categoria). A receita vem de destaques, plano profissional e pagamento protegido.
- **RN-BIZ-07:** O dinheiro do pedido **nunca passa pela conta do MAWI**: o PSP divide no momento do pagamento entre loja, entregador e plataforma (split). Isso é requisito regulatório (03 §pagamentos) e de caixa.

## 3. Simulação (planilha da F0)
A planilha `docs/anexos/simulacao-receita.xlsx` (F0-PR-03) projeta por cidade: lojas ativas, pedidos por dia, ticket médio, mix de verticais, take rate, custo de entrega, custo de PSP e CAC. A meta de equilíbrio por cidade é o critério para abrir a segunda cidade (90, F5).

## 4. Programa de divulgação (resumo)
Detalhado em [35](35-programa-divulgacao.md). A loja recebe **pontos de desconto de comissão** por post validado no Instagram marcando o @mawi. Teto mensal por loja e piso de comissão (RN-BIZ-04). Fica para a **F8**: depende de a loja ter pedidos de volume e de a conta oficial do MAWI no Instagram existir.
