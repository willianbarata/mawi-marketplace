# SPEC-<MÓDULO>-<NNN> — <Nome da funcionalidade>

Status: Rascunho | Aprovada | Implementada | Obsoleta
Módulo: <código do módulo>  ·  Fase: F<n>  ·  Autor: <nome>  ·  Data: AAAA-MM-DD
Specs relacionadas: <links>

## 1. Contexto e problema
Por que isso existe? Qual dor do cliente resolve? Quais atores (A01–A08, docs/01) e verticais usam? Há regra regulatória (docs/03)?

## 2. Histórias de usuário
- Como **<persona>**, quero **<ação>**, para **<benefício>**.

## 3. Regras de negócio
- RN-<MOD>-<nn>: ...

## 4. Critérios de aceite (viram testes)
- CA-<MOD>-<nn>: **Dado** <contexto>, **quando** <ação>, **então** <resultado verificável>.

## 5. Fora do escopo
- ...

## 6. Plano técnico
### 6.1 Domínio
Agregados, entidades e value objects afetados; invariantes; eventos de domínio.
### 6.2 Aplicação
Comandos e consultas (nome, entrada, saída, permissões).
### 6.3 API
| Método | Rota | Permissão | Módulo | Idempotente | Resposta |
|---|---|---|---|---|---|
### 6.4 Banco
Tabelas/colunas novas, índices (inclusive GiST para geo), dono do registro (`seller_id`/`customer_id`/`courier_id`), migração (expand/contract?).
### 6.5 Integrações e eventos
Eventos de integração publicados/consumidos; integrações externas.
### 6.6 Frontend
Telas (template usado), componentes novos, estados, comportamento no app (iOS/Android) e na web (`xs` e `lg`), rotas, deep links, permissões.
### 6.7 Segurança e LGPD
Dados pessoais/sensíveis, auditoria, riscos.
### 6.8 Observabilidade
Logs, métricas, alertas.

## 7. Plano de testes
| CA | Tipo de teste | Nome do teste |
|---|---|---|

## 8. Tarefas
- [ ] BE ...
- [ ] FE ...
- [ ] QA ...

## 9. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
