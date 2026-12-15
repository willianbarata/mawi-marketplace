# 30 — Desapega (classificados)

Status: Rascunho v0.1 · 2026-12-14

**Objetivo:** pessoas e lojas anunciam produtos e serviços locais em segundos; compradores acham por categoria, atributo e distância; o contato acontece pelo chat; a compra pode ser protegida.

## 1. Categorias (primeiro nível)
| Categoria | Exemplos de atributos | Observações |
|---|---|---|
| Veículos | tipo, marca, modelo, ano, km, câmbio, combustível, placa (final) | Plano profissional para revendas; sem pagamento protegido no MVP (valor alto, transferência em cartório) |
| Imóveis | venda/aluguel, tipo, quartos, área, condomínio, IPTU | Corretores e imobiliárias como profissionais (CRECI opcional para selo) |
| Celulares e eletrônicos | marca, modelo, armazenamento, estado, nota fiscal | Alvo principal do pagamento protegido |
| Casa e móveis | tipo, material, estado | Entrega pela rede (carro) em fase futura |
| Moda e beleza | tamanho, gênero, marca, estado | |
| Infantil | faixa etária, tipo | |
| Esportes e lazer | modalidade, tipo | |
| Agro e indústria | tipo, potência | |
| Animais (acessórios e serviços) | tipo | Venda de animais segue 03 §5.6 |
| Serviços | tipo de serviço, atende em domicílio | Contato e orçamento, sem pagamento no MVP |
| Vagas de emprego | área, regime, salário | Fase futura |

A árvore completa, com atributos, obrigatoriedade e regras, é dado do módulo `taxonomy`, versionado e editável no backoffice.

## 2. Ciclo do anúncio
```
Rascunho → Em análise → Publicado → (Pausado) → Vendido | Expirado | Removido
                 └──→ Recusado (motivo)
```

Regras:
- RN-CLS-01: Até 10 fotos, a primeira é a capa; o EXIF é removido; o tamanho é reduzido no servidor.
- RN-CLS-02: Validade de 60 dias; aviso 3 dias antes; renovar é grátis uma vez e depois conta como destaque "subir".
- RN-CLS-03: Limite de anúncios ativos por categoria para vendedor PF (parâmetro); acima, plano profissional.
- RN-CLS-04: Duplicata (mesmas fotos ou texto muito parecido do mesmo vendedor) é recusada.
- RN-CLS-05: Editar preço para baixo notifica quem favoritou; editar o título ou as fotos volta o anúncio para a análise automática.
- RN-CLS-06: Endereço do anúncio: só bairro e cidade são públicos (RN-GEO-02).
- RN-CLS-07: Itens proibidos (03 §5.6) são recusados pela categoria, pelo texto e pela imagem (RN-TNS-01).

## 3. Busca e descoberta
- Busca por texto com tolerância a erro, filtros por atributo, preço, distância (1, 5, 10, 25 km, cidade) e "com pagamento protegido".
- Ordenação: relevância (padrão), mais recentes, menor preço, mais perto.
- Alertas de busca salva (push quando aparece um anúncio novo que combina).
- Favoritos com aviso de redução de preço.
- Página pública indexável por anúncio e por categoria + cidade (SEO, 50 §SEO).

## 4. Chat
- Conversa por anúncio entre comprador e vendedor; texto, foto, localização aproximada para encontro, propostas de preço com aceite.
- Respostas rápidas; marcação "vendido para esta pessoa" (habilita avaliações mútuas).
- Alertas de segurança (RN-TNS-04). Bloquear e denunciar no próprio chat.
- RN-CLS-08: Mensagens são guardadas pelo prazo de disputa + prazo legal; apagar a conversa só some para quem apagou.

## 5. Pagamento protegido (`ProtectedPurchase`)
**Objetivo:** reduzir golpe e permitir que o MAWI ganhe na transação do Desapega.

Fluxo:
1. O vendedor (V1) aceitou o pagamento protegido no anúncio.
2. O comprador paga no app (Pix ou cartão) o preço combinado + a taxa (R5).
3. O valor fica em **custódia no PSP**.
4. Entrega em mãos: o comprador mostra um **código de 4 dígitos** ao receber; o vendedor digita no app e a venda se confirma. Ou entrega pela rede MAWI (fase futura).
5. Sem disputa em 48 h após a entrega declarada, o valor é liberado ao vendedor.

Regras:
- RN-CLS-09: Valor máximo por transação protegida, por nível de verificação (parâmetro).
- RN-CLS-10: Categorias sem proteção no MVP: veículos, imóveis, serviços.
- RN-CLS-11: Cancelamento antes da entrega devolve 100% ao comprador; a taxa é devolvida se o cancelamento for do vendedor.

Critérios:
- CA-CLS-01: **Dado** uma compra protegida paga, **quando** o vendedor digita o código correto, **então** a custódia é liberada para a subconta do vendedor, menos a taxa.
- CA-CLS-02: **Dado** o código errado 5 vezes, **então** a confirmação por código é bloqueada e o caso vai para o suporte.
- CA-CLS-03: **Dado** uma disputa aberta, **então** o valor não é liberado até a decisão (RN-SUP-01).

## 6. Destaques e plano profissional (`ads`)
| Produto | Efeito | Duração |
|---|---|---|
| Subir | O anúncio volta ao topo da ordenação por data | Uma vez |
| Destaque na categoria | Posição fixa no topo dos resultados da categoria + selo | 7 dias |
| Vitrine da home | Carrossel da home da cidade | 3 dias |
| Plano Profissional | Mais anúncios, painel de leads e estatísticas, selo, importação por planilha ou XML (revendas de veículos e imobiliárias) | Mensal |

- RN-CLS-12: Destaque comprado aparece marcado como "Destaque" (transparência).
- RN-CLS-13: Anúncio despublicado pela moderação perde o destaque sem reembolso; recusa por erro do sistema reembolsa.
