# 00 — Visão do produto

Status: Rascunho v0.1 · 2026-12-14

## 1. Problema
Na cidade média e pequena, comprar e vender localmente está espalhado em lugares que não foram feitos para isso:
- **Grupos de WhatsApp e Facebook** para desapegar, sem busca, sem reputação, com golpes frequentes;
- **apps nacionais de delivery** com comissões altas para o comerciante, que repassa no preço ou desiste do app. Água, gás e farmácia ficam de fora ou com pouca oferta;
- **marketplaces nacionais** em que a loja da esquina compete com o Brasil inteiro e o frete leva dias, quando o produto está a 2 km;
- o comerciante paga **um app por canal** e redigita cardápio, preços e estoque em cada um.

## 2. Proposta
**Um app local para comprar, vender e receber em casa o que existe na sua cidade.**

- **Desapega:** anuncie em 1 minuto com fotos, ache por categoria e distância, converse pelo chat. Pagamento protegido opcional: o vendedor só recebe depois que o comprador confirma.
- **Lojas:** as lojas da cidade num só carrinho, com entrega no mesmo dia ou retirada.
- **Entrega:** comida, remédio, água, gás, mercado, bebidas e pet, com acompanhamento em tempo real.
- **Benefícios:** cashback na carteira, cupons das lojas do bairro e o clube **MAWI+** com frete grátis.

## 3. Diferenciais contra os grandes
| Para quem | Diferencial |
|---|---|
| Comerciante | **Comissão menor** que a dos apps nacionais, repasse rápido, desconto de taxa por divulgação (35), integração gratuita com o MAWI Gestão (catálogo e pedidos sem redigitar) |
| Consumidor | Tudo da cidade num app, frete curto, cashback que volta para o comércio local, reputação de vizinhos verificados |
| Vendedor pessoa física | Anúncio grátis, chat sem expor o telefone, pagamento protegido contra golpe |
| Cidade | O dinheiro e os dados ficam no comércio local |

## 4. O que não é
- Não é white label nem SaaS multi-tenant. Esse papel é do MAWI Gestão.
- Não é nacional no lançamento: abre **cidade a cidade** (densidade de oferta antes de abrangência).
- Não estoca produtos (sem *first party* / estoque próprio) no horizonte deste documento.

## 5. Princípios
1. **Densidade local primeiro.** Uma cidade com oferta boa vale mais que dez cidades vazias.
2. **Confiança é produto:** verificação de vendedores, reputação, pagamento protegido, moderação e suporte humano.
3. **Mobile first, web para SEO:** o app é o uso diário; a web indexa anúncios e lojas no Google.
4. **Comerciante no centro:** onboarding em minutos, taxas transparentes, repasse previsível, ferramentas simples.
5. **Independente, mas integrável:** API de Parceiros aberta, MAWI Gestão como primeiro integrador.
6. **Conformidade desde o desenho** (03): farmácia, gás, álcool e itens proibidos têm regra no sistema, não só nos termos de uso.

## 6. Métricas norte
| Métrica | Definição |
|---|---|
| **GMV local** | Valor transacionado no app por cidade por mês |
| **Take rate** | Receita da plataforma ÷ GMV |
| **Pedidos por consumidor ativo** | Frequência mensal (delivery puxa a frequência) |
| **Tempo médio de entrega** | Do pagamento à entrega, por vertical |
| **Liquidez do Desapega** | % de anúncios com contato em 7 dias |
| **NPS** por ator | Consumidor, lojista, entregador |
| **Taxa de golpe** | Denúncias procedentes por 1.000 transações |

## 7. Riscos principais
| Risco | Mitigação |
|---|---|
| Ovo e galinha (sem lojas não há clientes, e vice-versa) | Lançar por cidade; trazer lojistas da base do MAWI Gestão; começar por verticais com pouca concorrência local (água e gás, farmácia) — ADR-006 |
| Logística cara | Começar com entrega da própria loja; rede de entregadores só com densidade (33) |
| Golpes no Desapega | Chat interno, verificação, pagamento protegido, detecção de padrões (20 §confiança) |
| Regulação (farmácia, gás, trabalho por plataforma, tributos) | 03 como critério de aceite; revisão jurídica antes de cada vertical |
| Reação dos grandes (descontos agressivos na cidade) | Relação próxima com o comércio local, integração com a gestão, custo baixo |
