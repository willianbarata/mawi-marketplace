# ADR-006 — Ordem de lançamento das verticais

Status: Aceita (aprovada pelo dono do produto em 2026-12-14)
Data: 2026-12-14

## Contexto
Lançar as três verticais juntas numa cidade dilui o esforço de trazer oferta (lojas, anúncios, entregadores) e atrasa a primeira receita. É preciso escolher por onde começar.

## Opções consideradas
| Ordem | Prós | Contras |
|---|---|---|
| **Entrega → Lojas → Desapega** | Receita por transação desde o primeiro pedido; alta frequência de uso (cria o hábito de abrir o app); **água e gás** são um nicho pouco atendido pelos grandes em cidades médias; restaurantes da base do MAWI Gestão entram rápido; os consumidores conquistados viram público para o Desapega | Exige logística e tempo real desde o início (mitigado pela entrega própria da loja); concorrência direta com o líder do delivery em restaurantes |
| Desapega → Lojas → Entrega | Mais barato de lançar (sem logística, sem pagamento obrigatório); SEO traz tráfego orgânico | Receita só com destaques e planos, que dependem de liquidez alta; competir com o líder de classificados sem diferencial forte; pouca frequência |
| Lojas → Entrega → Desapega | Ticket maior | Frequência baixa; carrinho com várias lojas é complexo para começar |

## Decisão (proposta)
**Entrega primeiro**, começando por **restaurantes + água e gás**, com entrega própria das lojas e pagamento no app com split (F2, M1). Depois **Lojas** com o conector do MAWI Gestão (F3), e então o **Desapega** (F4), quando já existir base de consumidores na cidade. Farmácia, mercado, bebidas e pagamento protegido vêm na F7, depois da revisão jurídica de cada um.

## Consequências
- O MVP precisa de tempo real, PSP com split e app do parceiro já na F2.
- A rede própria de entregadores só entra com densidade (F5); até lá, a loja entrega.
- Se a cidade piloto tiver um líder de delivery muito forte em restaurantes, inverter a ênfase para água, gás e lojas de bairro, sem mudar a arquitetura.
- Revisar ao fim do M1 com os números da cidade piloto.
