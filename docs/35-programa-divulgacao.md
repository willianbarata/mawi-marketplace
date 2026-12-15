# 35 — Programa de divulgação ("Divulgue e pague menos")

Status: Rascunho v0.1 · 2026-12-14 · Fase prevista: **F8** (depois de a loja ter volume e o perfil oficial @mawi existir)

## 1. Ideia
A loja (e, numa segunda etapa, o vendedor profissional do Desapega) **paga menos comissão** quando divulga o MAWI no Instagram: post ou reels marcando o perfil oficial com a hashtag da campanha e o link da loja no MAWI. A divulgação traz consumidores novos para a cidade, que é o custo mais caro do marketplace (CAC).

## 2. Como funciona
1. A loja ativa o programa no MAWI Parceiro e liga o **@ da loja** (sem senha: a loja só informa o @, e a validação é pela marcação).
2. Publica um post ou reels **marcando @mawi** (marcação na mídia ou menção na legenda) com a hashtag da campanha e a identificação de parceria (03 §7).
3. O MAWI detecta a publicação, confere as regras e calcula os pontos.
4. Os pontos viram **desconto percentual de comissão** por um período (ex.: 30 dias), respeitando o teto e o piso (RN-BIZ-04).

## 3. Detecção da publicação
| Meio | Como | Limitação |
|---|---|---|
| **API oficial (preferencial)** | Instagram Graph API da conta profissional do MAWI: mídias em que o @mawi foi **marcado** e **menções** em legendas (webhook de menções), conforme a documentação vigente da Meta | Exige conta profissional do MAWI e app aprovado pela Meta; a loja precisa ter perfil público e profissional; detalhes e permissões a confirmar na revisão do app (ADR futuro) |
| Envio manual do link | A loja cola o link do post; um operador ou rotina confere | Escala pior; usado como plano B |

Nada de raspagem (*scraping*) do Instagram: viola os termos de uso.

## 4. Regras
- RN-GRW-01: Contam só posts do @ ligado à loja, com a marcação ou menção ao @mawi **e** a hashtag da campanha ativa.
- RN-GRW-02: O post precisa ficar no ar por pelo menos 7 dias; uma rotina verifica de novo no 7º dia; post apagado antes perde os pontos.
- RN-GRW-03: Pontos por tipo: post no feed < reels; bônus por desempenho (alcance) só se a API disponibilizar esses dados com permissão da loja.
- RN-GRW-04: Teto mensal de desconto por loja e piso de comissão por cidade (RN-BIZ-04).
- RN-GRW-05: Desconto vale só para pedidos **criados** no período de vigência (sem efeito retroativo).
- RN-GRW-06: Conteúdo enganoso, ofensivo ou sem a identificação de parceria invalida os pontos e pode suspender a loja do programa.

## 5. Critérios
- CA-GRW-01: **Dado** um post do @ ligado à loja com marcação @mawi e a hashtag ativa, **quando** a verificação do 7º dia encontra o post, **então** o desconto é aplicado aos pedidos criados nos próximos 30 dias.
- CA-GRW-02: **Dado** que o post foi apagado no 3º dia, **então** nenhum desconto é aplicado.
- CA-GRW-03: **Dado** uma loja já no piso de comissão, **quando** ganha mais pontos, **então** a comissão não fica abaixo do piso.

## 6. Pré-requisitos (antes da F8)
- Perfil oficial @mawi profissional, com app aprovado pela Meta para as permissões necessárias.
- Revisão jurídica da publicidade de parceria (03 §7).
- Painel do programa no MAWI Parceiro e relatório de resultado (consumidores novos por loja via link com UTM).
