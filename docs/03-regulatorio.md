# 03 — Regulatório e compliance

Status: Rascunho v0.1 · 2026-12-14

> **Este documento não é parecer jurídico.** Ele lista o que o sistema precisa suportar para cada obrigação conhecida. Cada seção marcada com ⚖️ precisa de **validação por advogado** antes de a vertical abrir (tarefa F0-PR-04). Normas mudam: registre a data da revisão em cada item.

## 1. Consumidor e comércio eletrônico
- **Código de Defesa do Consumidor (CDC), art. 49 — direito de arrependimento:** em compra fora do estabelecimento, 7 dias a contar do recebimento. Vale para **Lojas**. Para alimentos e itens perecíveis da **Entrega**, a aplicação é discutida ⚖️ — a regra padrão do sistema: arrependimento não se aplica a item perecível já entregue, mas defeito e erro do pedido sempre geram reembolso.
- **Decreto 7.962/2013 (comércio eletrônico):** identificação clara do vendedor (razão social, CNPJ, endereço) na página da loja e no pedido; resumo do contrato antes de pagar; confirmação imediata do pedido; canal de atendimento.
- **Papel do marketplace:** o MAWI intermedia. A responsabilidade da plataforma perante o consumidor é tema de jurisprudência ⚖️. O sistema precisa: identificar o vendedor, guardar o histórico do pedido e do chat, mediar disputas e conseguir reembolsar.
- **Desapega entre pessoas físicas:** não é relação de consumo quando o vendedor não é fornecedor habitual ⚖️. Vendedor PF com volume de vendas de fornecedor habitual passa a ser tratado como profissional (RN-TNS-07, 20 §confiança).

## 2. Internet e dados
- **Marco Civil da Internet (Lei 12.965/2014):** guarda dos **registros de acesso a aplicações por 6 meses** (art. 15), em ambiente seguro. Retirada de conteúdo por ordem judicial, e por notificação nos casos previstos ⚖️. O sistema registra IP, porta e data/hora de cada acesso autenticado e de cada publicação de anúncio.
- **LGPD (Lei 13.709/2018):** base legal por finalidade, consentimento para marketing, direitos do titular (acesso, correção, portabilidade, exclusão) com prazo, encarregado (DPO) publicado, relatório de impacto para geolocalização e antifraude. Dados de saúde (receitas da farmácia) são **sensíveis**: acesso restrito ao farmacêutico da loja e prazo curto de retenção (RN-PHA-05).
- **Exposição mínima entre usuários:** o telefone e o endereço exato do vendedor PF não aparecem; o endereço do consumidor só vai para a loja e o entregador do pedido, e some do app do entregador após a entrega.

## 3. Pagamentos ⚖️
- O MAWI **não guarda nem movimenta dinheiro de terceiros**: usa um PSP autorizado com **split** e **subcontas** para cada vendedor (ADR-005). Isso evita que a plataforma seja tratada como instituição de pagamento ou subcredenciadora sem autorização do Banco Central.
- Pagamento protegido do Desapega = **custódia no PSP** (retenção até a confirmação), nunca na conta do MAWI.
- Cartão: tokenização no app e no navegador pelo SDK do PSP (PCI DSS fora do nosso escopo).
- KYC dos vendedores e entregadores é feito pelo PSP na abertura da subconta, complementado pela verificação do MAWI (20 §verificação).
- Prevenção à lavagem de dinheiro: limites por perfil, alertas de padrão atípico, bloqueio cautelar, registro das decisões.

## 4. Tributos ⚖️
- **Comissão do MAWI é serviço:** o MAWI emite **NFS-e** mensal (ou por pedido) para cada loja, pelo valor das comissões e taxas. O módulo `finance` gera esse relatório; a emissão usa um provedor fiscal (o mesmo critério do ADR-002 do MAWI Gestão).
- **A nota da venda é da loja,** não do MAWI. Lojas integradas ao MAWI Gestão emitem automaticamente; as outras informam no pedido a chave da nota (opcional no MVP, obrigatório onde a legislação estadual exigir do marketplace).
- **Reforma tributária (EC 132/2023, LC 214/2025):** plataformas digitais podem ser responsáveis pelo recolhimento de IBS/CBS em operações intermediadas, com split payment no pagamento. Precisa de análise do calendário de transição e de como o PSP vai suportar ⚖️. O modelo de dados guarda, por item do pedido, base, alíquotas e valores de IBS/CBS para não exigir migração depois.
- **ICMS e responsabilidade do marketplace:** alguns estados exigem informações ou atribuem responsabilidade a marketplaces ⚖️. Verificar o estado da cidade de lançamento.

## 5. Regras por vertical e categoria

### 5.1 Farmácia ⚖️
- Só **farmácias e drogarias licenciadas** (autorização da ANVISA — AFE — e licença sanitária local) vendem medicamentos. A verificação da loja exige esses documentos e o farmacêutico responsável (CRF) (RN-PHA-01).
- Venda remota segue a norma sanitária da ANVISA para farmácia e drogaria (RDC 44/2009 e atualizações). O sistema trata a plataforma como **canal da farmácia**: o pedido é da farmácia e ela responde pela dispensação.
- **Medicamentos controlados** (listas da Portaria SVS/MS 344/1998, como tarja preta e antimicrobianos com retenção de receita) **não são vendidos pelo app** no MVP (RN-PHA-02). Retenção de receita exige o original físico, o que inviabiliza o fluxo remoto.
- Medicamentos de prescrição não controlados: exigem a **foto da receita**, validada pelo farmacêutico antes do aceite (RN-PHA-03).
- Proibido: publicidade de medicamento de prescrição, e anúncio de medicamento no **Desapega** (RN-CLS-proibidos).

### 5.2 Gás (GLP) ⚖️
- Só **revendas autorizadas pela ANP** vendem GLP. A verificação exige a autorização e a classe da revenda, compatível com o tamanho do botijão (RN-GAS-01).
- Botijão (P13 etc.) só com **troca do vasilhame** ou venda do vasilhame em separado, conforme a marca. Entregador da revenda, nunca da rede genérica, salvo regulamentação que permita ⚖️ (RN-GAS-02).
- Proibido no Desapega: venda de GLP e de botijão cheio.

### 5.3 Bebidas alcoólicas ⚖️
- Venda proibida a menores de 18 anos (ECA, art. 243). Conta com idade declarada, e **verificação de documento na entrega**, com foto do documento ou checagem visual registrada pelo entregador (RN-DLV-08).
- Respeitar restrições municipais de horário de venda, quando existirem (configurável por cidade).

### 5.4 Água mineral
- Revenda com produto de fonte autorizada; galões com validade do vasilhame. Troca de vasilhame como no gás, sem exigência de autorização da ANP.

### 5.5 Alimentos
- A loja declara licença sanitária quando exigida pelo município. Alérgenos e informações obrigatórias no cadastro do item.

### 5.6 Itens e anúncios proibidos (todas as verticais)
Armas, munições e réplicas; drogas e acessórios para uso; medicamentos; animais silvestres e venda de animais em desacordo com a lei; documentos e dados pessoais; produtos falsificados e pirataria; produtos recolhidos (recall); itens roubados; serviços sexuais; esquemas financeiros, criptoativos de terceiros, "renda extra" e pirâmides; produtos que exigem registro (ANVISA, INMETRO, ANATEL) sem o registro; fogos de artifício; GLP. A lista é dado configurável e versionado (RN-TNS-02), não texto fixo.

## 6. Trabalho por plataforma ⚖️
Entregador é **autônomo**: escolhe quando ficar disponível, pode recusar ofertas sem punição automática, e recebe o valor da entrega informado antes de aceitar. Há debate legislativo sobre direitos dos trabalhadores de aplicativo: acompanhar e manter no sistema os dados que uma regra futura deve pedir (tempo logado, tempo em corrida, ganhos por hora, seguro). Seguro de acidente pessoal durante a entrega: avaliar já no lançamento da rede própria (F5).

## 7. Instagram e programa de divulgação ⚖️
- Uso da API oficial da Meta conforme os termos (35). Post patrocinado precisa da identificação de publicidade (regras do CONAR para publicidade de influenciador). O desconto de taxa é uma vantagem comercial: o post da loja deve trazer a marcação de parceria.
