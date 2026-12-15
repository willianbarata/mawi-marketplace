# 01 — Atores e jornadas

Status: Rascunho v0.1 · 2026-12-14

## 1. Atores

| ID | Ator | Descrição | Onde usa |
|---|---|---|---|
| A01 | **Visitante** | Navega sem conta (anúncios, lojas, cardápios) | Web e app |
| A02 | **Consumidor** | Compra, pede entrega, conversa, avalia, usa benefícios | App MAWI, web |
| A03 | **Vendedor PF** | Pessoa física que anuncia no Desapega. É um consumidor com perfil de vendedor | App MAWI, web |
| A04 | **Loja (vendedor PJ/MEI)** | Empresa verificada que vende em Lojas e/ou Entrega, e pode anunciar no Desapega como profissional | MAWI Parceiro (app e portal web) |
| A05 | **Equipe da loja** | Funcionários com papéis: dono, gerente, atendente, cozinha, expedição | MAWI Parceiro |
| A06 | **Entregador** | Autônomo cadastrado na rede MAWI, ou entregador próprio de uma loja | MAWI Entregador |
| A07 | **Operador MAWI** | Equipe interna: moderação, suporte, financeiro, comercial, gestor de cidade | Backoffice |
| A08 | **Integrador** | Sistema externo (MAWI Gestão, ERP, PDV) agindo em nome de uma loja | API de Parceiros |

Uma mesma pessoa pode ser A02, A03 e A06 com a mesma conta (perfis diferentes, uma identidade).

## 2. Jornadas principais

### J01 — Desapegar (A03)
Abrir o app → "Anunciar" → fotos (câmera) → categoria sugerida pela foto e pelo título → atributos da categoria → preço (sugestão por anúncios parecidos) → bairro (pelo GPS, sem expor o endereço) → publicar. O anúncio passa pela moderação automática e fica no ar em segundos. As mensagens chegam pelo chat. Venda combinada: marcar como vendido ou usar o pagamento protegido.

### J02 — Comprar no Desapega com pagamento protegido (A02)
Achar o anúncio → chat → "Comprar com proteção" → pagar (Pix ou cartão) → o valor fica retido → entrega em mãos (código de 4 dígitos) ou pelo entregador → o comprador confirma ou o prazo vence → o vendedor recebe. Em caso de problema: abrir disputa.

### J03 — Pedir comida (A02)
Home "Entrega" → categoria "Restaurantes" → loja aberta no raio → item com complementos → carrinho → endereço → pagamento → acompanhar (aceito, preparando, saiu, chegou) no mapa → avaliar.

### J04 — Pedir gás ou água (A02)
"Água e gás" → a revenda mais próxima com estoque → botijão de 13 kg com **troca do vasilhame** (padrão) ou vasilhame novo → horário (agora ou agendado) → pagamento no app ou na entrega → o entregador confirma a troca do vasilhame. Lembrete de recompra calculado pelo consumo do cliente.

### J05 — Farmácia (A02)
Busca do medicamento → farmácias com estoque → itens isentos de prescrição vão direto ao carrinho. Itens com prescrição exigem a foto da receita, validada pelo farmacêutico antes do aceite. Controlados não são vendidos no app (03 §farmácia).

### J06 — Comprar de lojas da cidade (A02)
Busca "tênis 42" → resultados de várias lojas, ordenados por distância e preço → carrinho com itens de duas lojas → um pagamento → dois pedidos (um por loja), cada um com sua entrega ou retirada → devolução em até 7 dias (direito de arrependimento).

### J07 — Entrar como loja (A04)
Site "Venda no MAWI" → CNPJ (dados preenchidos pela Receita) → verticais e categorias → documentos e licenças da categoria (alvará, AFE da farmácia, autorização da ANP para gás) → conta de recebimento (subconta no PSP) → catálogo (manual, planilha ou **importação do MAWI Gestão**) → horário e área de entrega → revisão MAWI → loja no ar.

### J08 — Operar pedidos (A05)
Pedido chega com som e notificação (MAWI Parceiro ou no próprio PDV/painel do MAWI Gestão, via integração) → aceitar dentro do prazo → preparar → chamar entregador (próprio ou da rede) → acompanhar → repasse na data combinada.

### J09 — Entregar (A06)
Ficar disponível → receber oferta (distância, valor, destino) → aceitar → coletar (código do pedido) → navegar → entregar (código do cliente ou foto) → ganho na carteira → saque.

### J10 — Divulgar e pagar menos taxa (A04)
Ativar o programa → postar no Instagram marcando @mawi com a hashtag da campanha → o MAWI detecta o post e valida → desconto de taxa aplicado no período (35).

### J11 — Moderar e dar suporte (A07)
Fila de anúncios suspeitos, denúncias, disputas e verificação de lojas, com prazos (SLA). Cada ação fica registrada na auditoria.
