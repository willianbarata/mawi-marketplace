# SPEC-LOG-001 — Módulo `couriers`: cadastro de entregadores da rede MAWI, veículos e validade de documentos

Status: **Implementada v1.0** (dono do produto, 2026-12-16)
Módulo: `couriers` (integrado com `identity`, `geo`, `audit`, `backoffice` e `courier`) · Fase: F5 — Rede MAWI de entregadores (Bloco D — Etapa 24, `F5-BE-01`) · Autor: Antigravity · Data: 2026-12-16
Specs relacionadas: [docs/33-logistica-entregadores.md](../33-logistica-entregadores.md) (§4, `RN-LOG-07`), [docs/03-regulatorio.md](../03-regulatorio.md) (§6), [SPEC-SEL-001](SPEC-SEL-001-cadastro-e-verificacao-de-lojas.md) (padrão de documentos com validade)

## 1. Contexto e problema
Na Fase F2 (`SPEC-DLV-001`), cada loja cadastrava seus próprios entregadores (`store_couriers`). Na Fase F5, abrimos a **Rede MAWI de entregadores autônomos**: pessoas físicas se cadastram na plataforma, enviam documentos e dados do veículo, passam por aprovação no Backoffice e escolhem livremente quando ficar online para receber ofertas de corrida.

Este módulo precisa cumprir a regra **RN-LOG-07** (documento vencido suspende automaticamente o entregador até a atualização), isolar dados sensíveis por conta e registrar dados operacionais exigidos pelo regulatório (`docs/03 §6`: tempo online, tempo em corrida e entregas concluídas).

## 2. Histórias de usuário
- **US-LOG1-01 (Cadastro do entregador)**: como **entregador autônomo**, quero cadastrar meu perfil (CPF, cidade de atuação, tipo de veículo e chave Pix no meu próprio CPF), enviar selfie, CNH/declaração, documento do veículo e antecedentes e enviar para análise.
- **US-LOG1-02 (Aprovação no Backoffice)**: como **operador MAWI**, quero analisar os documentos privados do entregador, aprovar ou recusar com motivo obrigatório e poder suspender/reativar perfis com trilha de auditoria.
- **US-LOG1-03 (Validade automática — `RN-LOG-07`)**: como **plataforma**, quero que qualquer documento vencido suspenda automaticamente o entregador (impedindo-o de ficar online e receber ofertas) até que envie documento atualizado e aprovado.
- **US-LOG1-04 (Disponibilidade autônoma)**: como **entregador aprovado**, quero alternar livremente entre **Online** e **Offline** e atualizar minha localização GPS enquanto online, registrando o histórico de tempo conectado (`docs/03 §6`).

## 3. Regras de negócio
- **RN-LOG1-01 (Tipos de veículo e documentos obrigatórios)**:
  - Veículos aceitos: `foot` (a pé), `bike` (bicicleta), `motorcycle` (moto), `car` (carro — apto para volumes grandes).
  - Documentos obrigatórios para submissão:
    - Todos os veículos: `selfie` e `background_check` (antecedentes, com validade).
    - `motorcycle` e `car`: exigem `cnh` (com data de validade) + `vehicle_doc` (CRLV, com data de validade) + placa e modelo.
    - `foot` e `bike`: exigem `declaration` (declaração de atividade sem veículo motorizado).
  - Todos os arquivos ficam em armazenamento privado (`IFileStorage` sob `private/couriers/{courierId}/...`), acessíveis apenas pelo próprio entregador ou operador com permissão `couriers.review`.
- **RN-LOG1-02 (CPF válido e chave Pix do próprio CPF)**:
  - Cadastro exige CPF válido (mesmo algoritmo de dígitos verificadores) e chave Pix do tipo `cpf` igual ao próprio CPF (ou validada para titularidade do mesmo CPF), preparando a subconta do PSP (`ADR-005`) e garantindo `RN-LOG-06`.
- **RN-LOG1-03 (Ciclo de status do perfil)**:
  - `Draft` → `PendingReview` → `Approved` / `Rejected` → `SuspendedDocumentExpired` / `SuspendedManual`.
  - Apenas entregadores em `Approved` podem ficar online (`IsOnline = true`) e receber ofertas de despacho.
- **RN-LOG-07 (Suspensão automática por documento vencido)**:
  - Job periódico diário (`CourierDocumentExpirationJob`) e endpoint administrativo `POST /api/v1/admin/couriers/process-expirations`: ao detectar qualquer documento obrigatório aprovado com `ExpiresAt < now`, transiciona o entregador para `SuspendedDocumentExpired`, força `IsOnline = false` (encerrando sessão aberta), registra auditoria e emite `CourierSuspendedIntegrationEvent`.
  - Ao reenviar documento válido e ser re-aprovado no Backoffice, volta para `Approved`.
- **RN-LOG1-04 (Registro de disponibilidade — `docs/03 §6`)**:
  - Cada transição `Offline → Online` abre uma `CourierAvailabilitySession` (`StartedAt`); a transição `Online → Offline` (ou suspensão) encerra (`EndedAt`), acumulando o tempo logado para transparência e conformidade.

## 4. Critérios de aceite (viram testes)
- **CA-LOG1-01 (Cadastro, documentos por veículo e aprovação)**: **Dado** um entregador de `motorcycle`, **quando** tenta submeter sem `cnh` ou `vehicle_doc`, **então** recebe `400`; após enviar todos os documentos obrigatórios e operador aprovar, o status vira `approved` e ele consegue ficar online (`PUT /api/v1/courier/availability`).
- **CA-LOG1-02 (Documento vencido suspende automaticamente — `RN-LOG-07`)**: **Dado** um entregador aprovado e online cuja CNH vence, **quando** a rotina de validade roda, **então** o entregador passa para `suspended_document_expired`, fica offline (`IsOnline = false`) e uma tentativa de voltar online retorna `409` até a atualização e re-aprovação do documento.
- **CA-LOG1-03 (Isolamento entre entregadores)**: entregador A não lê perfil, documentos nem altera disponibilidade do entregador B (`403`/`404`).

## 5. Desenho técnico
- Novo módulo **`Couriers`** (`Mawi.Market.Modules.Couriers.{Contracts,Domain,Application,Infrastructure}`, schema `couriers`, migração `InitialCouriers`).
- Contratos em `Couriers.Contracts`:
  - `CouriersModuleInfo` (`Code = "couriers"`, `Schema = "couriers"`), `CouriersPermissions` (`Review = "couriers.review"`, `Manage = "couriers.manage"`).
  - `ICourierDirectory`: `ListEligibleOnlineCouriersAsync(city, vehicleTypes, ct)`, `GetCourierProfileAsync(accountId, ct)`, `RecordOfferStatsAsync(accountId, accepted, completed, cancelledAfterAccept, deliverySeconds, ct)`, `UpdateCourierLocationAsync(accountId, lat, lng, ct)`.
- Endpoints:
  - Entregador (`/api/v1/courier/*`, autenticado): `GET /profile`, `PUT /profile`, `POST /documents` (upload multipart privado), `POST /submit`, `PUT /availability` (online/offline + lat/lng), `GET /indicators`.
  - Backoffice (`/api/v1/admin/couriers/*`, `couriers.review` / `couriers.manage`): `GET /` (filtro por status/cidade), `GET /{id}/documents/{docId}` (download privado), `POST /{id}/approve`, `POST /{id}/reject`, `POST /{id}/suspend`, `POST /process-expirations`.
- Frontend: aba **Entregadores** no `apps/backoffice` (`CouriersAdmin.tsx`) para revisão de documentos e aprovação/suspensão.

## 6. Plano de testes
- Unidade (`Couriers.UnitTests`): validação de CPF/veículo/documentos obrigatórios, expiração `RN-LOG-07`, cálculo de taxa de aceite e sessões online.
- Integração (`CouriersTests`): `CA_LOG1_01..03`, isolamento e `ArchitectureTests`.

## 7. Tarefas
- [x] BE criar módulo `Couriers` (`Contracts`, `Domain`, `Application`, `Infrastructure`, `InitialCouriers`) + job de validade `RN-LOG-07`
- [x] BE `Couriers.UnitTests`, `CouriersTests` (`CA_LOG1_01..03`) e `ArchitectureTests`
- [x] FE regenerar `@mawi-market/api-client` e criar aba **Entregadores** no `apps/backoffice`
- [x] QA unitários e checks frontend. A suíte de integração está pronta, mas requer Docker/ PostgreSQL disponível no ambiente de execução.

## 8. Decisões em aberto (para aprovação do dono do produto)
1. **Chave Pix de recebimento**: exigir no cadastro que a chave Pix informada seja o próprio CPF do entregador (`RN-LOG-06`). *(Recomendação: sim — garante titularidade sem depender de conta bancária manual.)*
2. **Validade padrão de antecedentes (`background_check`)**: 180 dias quando não informada data específica pelo operador. *(Recomendação: sim, parametrizável em `CouriersOptions`.)*

## 9. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-16 | 0.1 | Proposta inicial do módulo `couriers` (`F5-BE-01`, Etapa 24) | Antigravity |
| 2026-12-16 | 1.0 | Módulo, telas de revisão, validade documental e testes implementados | Codex |
