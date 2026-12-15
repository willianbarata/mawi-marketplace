# SPEC-TAX-001 — Árvore de categorias e regras por categoria

Status: Aprovada (dono do produto, 2026-12-14)
Módulo: `taxonomy` · Fase: F1 (F1-BE-04, F1-WEB-02) · Autor: Claude · Data: 2026-12-14
Specs relacionadas: [docs/03](../03-regulatorio.md), [SPEC-SEL-001](SPEC-SEL-001-cadastro-de-loja.md), [SPEC-CAT-001](SPEC-CAT-001-catalogo.md)

## 1. Contexto e problema
As três verticais organizam tudo por categoria (Entrega: restaurantes, água e gás...; Lojas: moda, casa...; Desapega: celulares, móveis...). A categoria também carrega **regras legais**: gás exige ANP, bebida exige 18+, alguns itens são proibidos. Essas regras precisam ser dados editáveis (com histórico), não código espalhado.

## 2. Histórias de usuário
- Como **consumidor**, quero navegar por categorias claras em cada vertical.
- Como **operador**, quero criar e reordenar categorias e definir as regras de cada uma, sem depender de desenvolvedor.
- Como **lojista**, quero escolher em quais categorias minha loja atua, para aparecer no lugar certo.

## 3. Regras de negócio
- RN-TAX-01: Árvore por vertical (Entrega, Lojas, Desapega), até 3 níveis; cada categoria tem nome, slug único na vertical, ícone, ordem e status (ativa/oculta).
- RN-TAX-02: Regras por categoria (herdadas pelos filhos, podem ser reforçadas, nunca afrouxadas): **licença exigida** (tipo), **idade mínima**, **proibida** (não aceita itens), **horário restrito** (por cidade).
- RN-TAX-03: Atributos por categoria (ex.: botijão: tipo P13/P45; água: volume, com/sem vasilhame), com tipo (texto, número, lista, sim/não) e obrigatoriedade.
- RN-TAX-04: Toda mudança de regra é versionada (quem, quando, antes/depois) e aplicada aos itens existentes por evento (ex.: categoria passa a exigir licença → itens de lojas sem licença saem do ar).
- RN-TAX-05: Categoria com itens não é excluída, só ocultada.

## 4. Critérios de aceite
- CA-TAX-01: **Dado** a categoria "Gás de cozinha" exigindo licença ANP, **quando** a subcategoria "Botijão P13" é criada, **então** herda a exigência.
- CA-TAX-02: **Dado** uma categoria com 18+, **quando** o operador tenta remover a idade mínima numa subcategoria, **então** recebe `taxonomy.rule_cannot_relax`.
- CA-TAX-03: **Dado** uma mudança de regra, **quando** salva, **então** o histórico mostra o operador, a data e os valores anteriores.
- CA-TAX-04: **Dado** uma categoria com itens, **quando** o operador pede exclusão, **então** ela é ocultada e os itens continuam acessíveis à loja.

## 5. Fora do escopo
- Sugestão automática de categoria por foto/título (Desapega, F4).
- Árvore completa de Lojas e Desapega: a F1 cria só a árvore da **Entrega** para o piloto; as outras entram em F3/F4.

## 6. Plano técnico
### 6.1 Domínio
`Category` (raiz): vertical, pai, nome, slug, ícone, ordem, status, `CategoryRules` (VO), atributos. `CategoryRuleChange` (histórico). Evento `CategoryRulesChanged`.
### 6.2 Aplicação
Operador: `CreateCategory`, `UpdateCategory`, `MoveCategory`, `SetRules`, `SetAttributes`, `HideCategory`. Público: `GetTree(vertical, cityId)`.
### 6.3 API
| Método | Rota | Permissão | Resposta |
|---|---|---|---|
| GET | `/api/v1/public/categories?vertical=` | anônimo (cache 5 min) | 200 árvore |
| GET/POST | `/api/v1/admin/categories?vertical=` | `taxonomy.manage` | 200/201 |
| PATCH | `/api/v1/admin/categories/{id}` (nome, slug, ícone) | `taxonomy.manage` | 204 |
| POST | `/api/v1/admin/categories/{id}/move` \| `hide` \| `show` | `taxonomy.manage` | 204 |
| PUT | `/api/v1/admin/categories/{id}/rules` \| `attributes` | `taxonomy.manage` | 204 |
| DELETE | `/api/v1/admin/categories/{id}` (com itens ou filhas: oculta) | `taxonomy.manage` | 200 |
| GET | `/api/v1/admin/categories/{id}/history` | `taxonomy.manage` | 200 |
### 6.4 Banco
Schema `taxonomy`: `categories` (caminho materializado para consultas de subárvore), `category_attributes`, `category_rule_changes`. Sem dono de vendedor (dado da plataforma).
### 6.5 Integrações e eventos
`CategoryRulesChanged` consumido por `catalog` (reavaliar itens) e pelo motor de busca.
### 6.6 Frontend
Backoffice: árvore arrastável, painel de regras e atributos, histórico. App/web: ícones de categoria na home da vertical.
### 6.7 Segurança
Só operadores com `taxonomy.manage`; histórico imutável.
### 6.8 Observabilidade
Itens afetados por mudança de regra (log com contagem).

## 7. Plano de testes
| CA | Tipo | Nome do teste |
|---|---|---|
| CA-TAX-01..02 | Unidade (domínio) | `CA_TAX_0x_...` |
| CA-TAX-03..04 | Integração | `CA_TAX_0x_...` |

## 8. Tarefas
- [x] BE módulo `taxonomy` + seed da árvore da Entrega
- [x] FE backoffice de categorias
- [x] QA testes da seção 7 (CA-TAX-01..02 em `CategoryRulesTests` e pela API; CA-TAX-03 em `TaxonomyTests`; CA-TAX-04 em `CatalogTests`, com itens de verdade; E2E `categorias`)

## 9. Pontos em aberto
1. **Árvore inicial da Entrega** proposta: Restaurantes (Pizza, Lanches, Japonesa, Brasileira, Açaí e sorvete, Doces), Água e gás (Água mineral, Gás de cozinha), Bebidas (F7). Aprovar ou ajustar.

### 9.1 Notas da implementação (v1.1)
- **Rotas**: o "PATCH" único virou ações separadas (mover, regras, atributos, ocultar/mostrar, excluir), cada uma com seu histórico; tabela do §6.3 atualizada.
- **Regras**: a tela envia as regras que valem na categoria (as herdadas já vêm marcadas). Tirar ou afrouxar uma herdada devolve `taxonomy.rule_cannot_relax` (CA-TAX-02). A regra efetiva (herdada + própria) fica materializada na categoria e é recalculada na subárvore quando a mãe muda ou a categoria é movida; a mudança publica `CategoryRulesChangedIntegrationEvent` com todas as categorias afetadas, e o catálogo tira do ar (ou devolve) os itens (RN-TAX-04).
- **Janela de venda** (horário restrito): uma janela por categoria, na hora local da loja; "por cidade" fica para quando houver regra municipal diferente (F7, bebidas).
- **Banco**: atributos e regras em jsonb dentro de `categories` (sem a tabela `category_attributes`); histórico em `category_rule_changes` (antes/depois em jsonb, quem e quando).
- **Exclusão** (RN-TAX-05): categoria com filhas ou com itens (o catálogo responde por `ICategoryUsage`) é ocultada; sem uso, é apagada.
- **Árvore pública**: cada nó já traz os atributos efetivos (o formulário de item do Portal usa).
- **Backoffice**: reordenação por botões ↑/↓ em vez de arrastar (acessível pelo teclado); arrastar fica para depois, se fizer falta.
- **Seed** (§9, ponto 1, ainda aberto para o dono): a árvore proposta foi criada; "Bebidas" entra **oculta**, com 18+ e venda das 08:00 às 23:00, até a F7. Gás de cozinha exige a autorização ANP; Água mineral e Gás têm os atributos volume/com vasilhame e botijão/troca.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-14 | 0.1 | Rascunho inicial | Claude |
| 2026-12-14 | 1.0 | Aprovada pelo dono do produto; pontos em aberto seguem pendentes sem bloquear o início | Dono do produto |
| 2026-12-15 | 1.1 | Implementada: rotas reais, regras materializadas e propagadas, atributos na árvore pública, reordenação por botões (§9.1) | Claude |
