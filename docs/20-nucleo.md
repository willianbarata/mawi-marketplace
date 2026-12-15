# 20 — Núcleo

Status: Rascunho v0.1 · 2026-12-14

Módulos usados por todas as verticais. Cada seção vira uma ou mais specs em `specs/` antes de implementar.

---

## 20.1 Identidade (`identity`)
**Objetivo:** uma conta por pessoa, com vários perfis, e entrada sem atrito.

- `Account`: telefone verificado (obrigatório), e-mail, nome, data de nascimento (exigida para bebidas), CPF (exigido para vender, receber e pagamento protegido), status.
- `Profile`: `Customer`, `Seller` (PF), `StoreMember` (ligado a uma loja com papel), `Courier`, `Operator`.
- Login: OTP por WhatsApp ou SMS; Google e Apple; sessão por dispositivo com revogação.

Regras:
- RN-IDN-01: Um CPF só pode estar em uma conta. Tentativa de reuso abre verificação manual.
- RN-IDN-02: OTP expira em 5 min, no máximo 5 tentativas; limite de envios por número e por IP por hora.
- RN-IDN-03: Equipe de loja e operadores usam 2FA (OTP + dispositivo confiável).
- RN-IDN-04: Excluir a conta (LGPD) anonimiza dados pessoais e mantém o que a lei exige guardar (pedidos, notas, registros de acesso pelo prazo legal).

Critérios:
- CA-IDN-01: **Dado** um telefone novo, **quando** o usuário confirma o OTP, **então** a conta é criada com o perfil consumidor e uma sessão ativa.
- CA-IDN-02: **Dado** 5 OTPs errados, **quando** tenta o sexto, **então** recebe bloqueio temporário e o evento vai para o antifraude.

---

## 20.2 Vendedores e verificação (`sellers`)
**Objetivo:** saber quem vende e se pode vender aquela categoria.

Níveis de verificação:
| Nível | Exigência | Libera |
|---|---|---|
| V0 | Telefone verificado | Anunciar no Desapega (limite baixo de anúncios ativos) |
| V1 | CPF válido + selfie com documento (via PSP/serviço de KYC) | Pagamento protegido, mais anúncios, selo "Identidade verificada" |
| L1 | CNPJ ativo (consulta pública) + subconta aprovada no PSP | Loja em Lojas e Entrega |
| L2 | Licenças da categoria (AFE + licença sanitária + CRF para farmácia; ANP para gás; alvará quando exigido) | Categorias reguladas |

Regras:
- RN-SEL-01: Categoria regulada só fica disponível com a licença válida; a data de validade gera aviso 30 dias antes e **suspende a categoria** no vencimento.
- RN-SEL-02: Loja com sócio ou CPF bloqueado por fraude não é aprovada.
- RN-SEL-03: Papéis da equipe: dono, gerente, atendente, cozinha/expedição, financeiro. Só o dono altera conta de recebimento.
- RN-SEL-04: Loja nova passa por **revisão humana** antes de ficar visível (SLA de 24 h úteis).

Critérios:
- CA-SEL-01: **Dado** uma farmácia sem AFE cadastrada, **quando** tenta publicar um medicamento, **então** recebe `sellers.license_required` e o item não é publicado.
- CA-SEL-02: **Dado** uma licença vencendo hoje, **quando** a rotina diária roda, **então** a categoria fica suspensa e a loja é notificada.

---

## 20.3 Cidades, endereços e áreas (`geo`)
- `ServiceCity`: cidade atendida, status (pré-lançamento, aberta, pausada), verticais ativas, fuso, parâmetros (taxas, horário de bebidas).
- `Address`: geocodificado (ponto), complemento, referência; validado no mapa pelo usuário.
- `DeliveryArea` da loja: raio, polígono desenhado, ou lista de bairros; com taxa e tempo por faixa.

Regras:
- RN-GEO-01: Pedido só é aceito se o endereço estiver dentro da área de entrega da loja (ou for retirada).
- RN-GEO-02: Anúncio do Desapega mostra o **bairro**, nunca a coordenada exata; a distância é arredondada (ex.: "a 2 km").
- RN-GEO-03: Cidade em pré-lançamento aceita cadastro de lojas e anúncios, mas não aparece para consumidores.

---

## 20.4 Pagamentos e carteira (`payments`, `wallet`)
**Objetivo:** cobrar, dividir e repassar sem o dinheiro passar pela conta do MAWI (RN-BIZ-07).

- Métodos: Pix, cartão de crédito tokenizado, carteira MAWI, e **pagamento na entrega** (dinheiro ou maquininha da loja) quando a loja permitir.
- `Charge` por checkout; `Split` por pedido: loja, entregador da rede (quando houver), plataforma.
- `Escrow` (pagamento protegido): retenção no PSP até a confirmação ou o prazo.
- `Payout`: repasse para a subconta da loja, conforme o prazo do método (Pix D+0/D+1, cartão conforme o contrato).
- `Wallet` do consumidor: saldo de cashback (não sacável, com validade) e créditos de reembolso (usáveis em compras). Do entregador: ganhos sacáveis.

Regras:
- RN-PAY-01: Confirmação só por **webhook verificado + consulta ao PSP**; nunca pelo retorno do app.
- RN-PAY-02: Webhook repetido não duplica efeito (idempotência pelo id do evento).
- RN-PAY-03: Estorno parcial por item; o split é revertido proporcionalmente (comissão do MAWI incluída).
- RN-PAY-04: Pedido pago na entrega não tem split: a comissão vira **débito da loja**, descontado do próximo repasse ou cobrado em fatura.
- RN-WAL-01: Cashback só libera após o fim do prazo de arrependimento ou da entrega (perecível), para evitar fraude.
- RN-WAL-02: Saldo da carteira é razão contábil (lançamentos imutáveis); o saldo é soma, nunca campo editável.

Critérios:
- CA-PAY-01: **Dado** um checkout com itens de 2 lojas pago por Pix, **quando** o PSP confirma, **então** são criados 2 pedidos e o split credita cada loja com o próprio líquido.
- CA-PAY-02: **Dado** o mesmo webhook recebido 3 vezes, **então** o pedido é confirmado uma única vez.
- CA-WAL-01: **Dado** cashback de R$ 5 num pedido de Lojas, **quando** o prazo de 7 dias termina sem devolução, **então** o valor fica disponível na carteira.

---

## 20.5 Avaliações e reputação (`reviews`)
- Consumidor avalia loja e entregador após o pedido; comprador e vendedor se avaliam no Desapega após a venda marcada ou o pagamento protegido.
- Reputação = média ponderada por recência + taxas operacionais (cancelamento, atraso, disputa perdida).
- RN-REV-01: Só avalia quem transacionou; uma avaliação por pedido por direção; editável por 7 dias.
- RN-REV-02: A loja pode responder publicamente uma vez. Avaliação com ofensa ou dado pessoal vai para a moderação.

---

## 20.6 Confiança e segurança (`trust`)
**Objetivo:** impedir golpe, item proibido e abuso, com o menor atrito possível para quem é honesto.

- Moderação de anúncio: regras (palavras, preço muito abaixo do mercado, categoria proibida), classificador de imagem e texto, e fila humana para os casos duvidosos.
- Chat: detecção de links externos, pedidos de pagamento fora do app, telefones e padrões de golpe conhecidos (falso comprovante, "intermediário"), com aviso ao usuário.
- Denúncias por anúncio, loja, usuário, mensagem e avaliação, com motivo; fila com SLA.
- Sinais de risco por conta e dispositivo; bloqueios graduais (aviso, limite, suspensão, banimento) com registro e recurso.

Regras:
- RN-TNS-01: Anúncio com termo ou categoria proibida não é publicado; o vendedor vê o motivo.
- RN-TNS-02: A lista de itens proibidos (03 §5.6) é dado versionado, editável pelo backoffice, com histórico.
- RN-TNS-03: 3 denúncias procedentes de usuários diferentes despublicam o anúncio até a revisão.
- RN-TNS-04: O chat nunca bloqueia telefone ou link, mas mostra um alerta e registra o sinal de risco.
- RN-TNS-05: Toda decisão de moderação guarda: quem, quando, regra ou motivo, e evidência.
- RN-TNS-06: Usuário banido não consegue criar nova conta com o mesmo CPF, telefone ou dispositivo.
- RN-TNS-07: Vendedor PF com mais de N vendas no mês (parâmetro por cidade) é convidado a virar profissional; acima de 2N, passa a ser exigido.

Critérios:
- CA-TNS-01: **Dado** um anúncio com o título "iPhone 15 lacrado R$ 300" (preço 80% abaixo da mediana da categoria), **quando** é publicado, **então** vai para a fila humana e não fica visível.
- CA-TNS-02: **Dado** uma mensagem com "me paga por fora no Pix", **então** o destinatário vê o alerta de segurança e o sinal fica no histórico.

---

## 20.7 Suporte e disputas (`support`)
- Chamados por pedido ou anúncio, com chat entre usuário e operador; macros e SLAs.
- Disputa do pagamento protegido e de pedidos: abertura, prazo de resposta da outra parte, provas (fotos, chat), decisão do operador, reembolso total ou parcial.
- RN-SUP-01: Abrir disputa congela o repasse daquele valor até a decisão.
- RN-SUP-02: Sem resposta do vendedor em 48 h, a disputa é decidida a favor do comprador.

---

## 20.8 Notificações (`notifications`)
Push, WhatsApp (API oficial), e-mail e SMS, com preferências por tipo e consentimento para marketing (LGPD). Mensagens transacionais (pedido, entrega, OTP) não dependem de consentimento de marketing.

---

## 20.9 Financeiro (`finance`)
- Extrato por pedido e por loja (RN-BIZ-03), relatório mensal, débitos de pedidos pagos na entrega, ajustes manuais auditados.
- **NFS-e da comissão** por loja por mês (03 §4).
- Conciliação diária com o extrato do PSP: diferença gera alerta.
- RN-FIN-01: Ajuste manual exige motivo e aprovação de um segundo operador acima de um valor.
