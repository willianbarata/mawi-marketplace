# SPEC-IDN-001 — Login por telefone e conta única

Status: Aprovada (dono do produto, 2026-12-14)
Módulo: `identity` · Fase: F1 (F1-BE-01, F1-APP-01, F1-APP-02) · Autor: Claude · Data: 2026-12-14
Specs relacionadas: [docs/20 §20.1](../20-nucleo.md), [SPEC-SEL-001](SPEC-SEL-001-cadastro-de-loja.md), [SPEC-AUD-001](SPEC-AUD-001-auditoria-e-registros-de-acesso.md)

## 1. Contexto e problema
Hoje existe só o login de demonstração (conta fictícia, sem senha). Para a cidade piloto, consumidores (A02), equipes de loja (A05), entregadores (A06) e operadores (A07) precisam entrar com segurança e sem atrito. Em cidades médias o WhatsApp é o canal mais confiável; senha é atrito e fonte de golpe. Uma pessoa tem **uma conta** e vários perfis (consumidor, membro de loja, entregador).

## 2. Histórias de usuário
- Como **consumidor**, quero entrar só com meu celular e um código, para pedir sem criar senha.
- Como **dono de loja**, quero que minha equipe entre no MAWI Parceiro com o próprio celular, para eu não compartilhar acesso.
- Como **qualquer usuário**, quero ver e encerrar as sessões dos meus aparelhos, para cortar o acesso de um celular perdido.
- Como **operador**, quero bloquear uma conta suspeita, para conter fraude.
- Como **titular de dados**, quero excluir minha conta, como garante a LGPD.

## 3. Regras de negócio
- RN-IDN-01: Um CPF só pode estar em uma conta (o CPF é pedido só quando necessário: vender, receber, pagamento protegido).
- RN-IDN-02: O código (OTP) tem 6 dígitos, vale 5 minutos e aceita até 5 tentativas. Limites de envio: 5 por número por hora e 20 por IP por hora.
- RN-IDN-03: Equipe de loja e operadores: 2º fator = aparelho confiável. Aparelho novo exige OTP de novo, mesmo com sessão.
- RN-IDN-04: Excluir a conta anonimiza nome, e-mail, telefone e CPF, e mantém o que a lei exige (pedidos, notas, registros de acesso por 6 meses).
- RN-IDN-05: Sessão = token de acesso curto (15 min) + token de renovação por aparelho (30 dias, rotativo). Revogar a sessão invalida a renovação na hora.
- RN-IDN-06: O telefone é a identidade principal; trocar de telefone exige OTP no número novo **e** confirmação no antigo (ou suporte, se perdeu o chip).
- RN-IDN-07: Conta bloqueada não recebe OTP nem renova sessão; a mensagem é neutra ("não foi possível entrar, fale com o suporte").

## 4. Critérios de aceite
- CA-IDN-01: **Dado** um telefone novo, **quando** o usuário confirma o OTP, **então** a conta é criada com o perfil consumidor e uma sessão ativa.
- CA-IDN-02: **Dado** 5 OTPs errados, **quando** tenta o sexto, **então** recebe bloqueio temporário (15 min) e o evento vai para o antifraude.
- CA-IDN-03: **Dado** um telefone já cadastrado, **quando** confirma o OTP, **então** entra na mesma conta (não cria outra).
- CA-IDN-04: **Dado** 5 envios de OTP para o mesmo número na última hora, **quando** pede o 6º, **então** recebe `identity.otp_rate_limited` com o tempo de espera.
- CA-IDN-05: **Dado** duas sessões em aparelhos diferentes, **quando** o usuário encerra uma, **então** a renovação daquele aparelho falha e a outra continua.
- CA-IDN-06: **Dado** um membro de loja num aparelho novo, **quando** entra no MAWI Parceiro, **então** precisa confirmar OTP mesmo tendo sessão no app do consumidor.
- CA-IDN-07: **Dado** um CPF já usado em outra conta, **quando** é informado, **então** recebe `identity.cpf_in_use` e abre verificação manual.
- CA-IDN-08: **Dado** um pedido de exclusão, **quando** processado, **então** os dados pessoais ficam anonimizados e os pedidos continuam no histórico da loja sem dados do titular.

## 5. Fora do escopo
- Login com Google e Apple (F1.1, depois do piloto: exige conta Apple Developer e revisão das lojas).
- Verificação de identidade com selfie (nível V1, vai com o Desapega na F4).
- Login de integradores (A08): OAuth da API de Parceiros, F3.

## 6. Plano técnico
### 6.1 Domínio
- `Account` (raiz): `Phone` (VO, E.164 BR), `Email?`, `Name`, `BirthDate?`, `Cpf?`, `Status` (Active, Blocked, Deleted), perfis.
- `OtpChallenge` (raiz, curta duração): telefone, hash do código, tentativas, expiração, canal (WhatsApp/SMS), finalidade (login, troca de telefone).
- `Session` (raiz): conta, aparelho (id, nome, plataforma), hash do refresh token atual, criada/última atividade, revogada.
- Eventos: `AccountCreated`, `AccountBlocked`, `AccountDeleted`, `SessionRevoked`.
### 6.2 Aplicação
`RequestOtp`, `VerifyOtp` (cria conta ou entra), `RefreshSession`, `RevokeSession`, `ListSessions`, `UpdateProfile`, `SetCpf`, `RequestAccountDeletion`; operador: `BlockAccount`, `UnblockAccount`.
### 6.3 API
| Método | Rota | Permissão | Idempotente | Resposta |
|---|---|---|---|---|
| POST | `/api/v1/auth/otp` | anônimo (rate limit) | não | 202 |
| POST | `/api/v1/auth/otp/verify` | anônimo | não | 200 tokens |
| POST | `/api/v1/auth/refresh` | refresh token | não | 200 tokens |
| GET/DELETE | `/api/v1/me/sessions[/{id}]` | autenticado | sim | 200/204 |
| GET/PATCH | `/api/v1/me` | autenticado | sim | 200 |
| POST | `/api/v1/me/deletion` | autenticado | sim | 202 |
| POST | `/api/v1/admin/accounts/{id}/block` | `identity.block` | sim | 204 |
### 6.4 Banco
Schema `identity`: `accounts` (índice único em telefone e em CPF não nulo), `otp_challenges` (TTL, limpeza diária), `sessions`, `devices`. Dados pessoais só neste schema.
### 6.5 Integrações e eventos
Porta `IOtpSender` com adaptadores WhatsApp (API oficial da Meta, mensagem de autenticação) e SMS (provedor a escolher); fallback para SMS se o WhatsApp falhar em 30 s. Eventos para `sellers`, `audit` e `trust`.
### 6.6 Frontend
App MAWI, MAWI Parceiro e MAWI Entregador: tela de telefone → tela de código (autopreenchimento do SMS no Android, campo de 6 dígitos) → nome na primeira vez. Web: mesmo fluxo. Tela "Meus aparelhos". O login de demonstração continua só em Development.
### 6.7 Segurança e LGPD
OTP e refresh token guardados só como hash. Telefone e CPF são dados pessoais: mascarados nos logs. Base legal: execução de contrato. Acessos registrados (SPEC-AUD-001).
### 6.8 Observabilidade
Métricas: OTP enviados por canal, taxa de entrega, taxa de conversão OTP→login, bloqueios. Alerta se a taxa de entrega do WhatsApp cair abaixo de 90%.

## 7. Plano de testes
| CA | Tipo | Nome do teste |
|---|---|---|
| CA-IDN-01..04, 07 | Integração (API) | `CA_IDN_0x_...` |
| CA-IDN-05, 06 | Integração | `CA_IDN_05_Revogar_sessao_...`, `CA_IDN_06_...` |
| CA-IDN-08 | Integração | `CA_IDN_08_Exclusao_anonimiza_...` |
| Fluxo de login | E2E web (Playwright) e app (Maestro) | `login-otp` |

## 8. Tarefas
- [x] BE módulo `identity` (domínio, casos de uso, API, migração)
- [ ] BE adaptadores de OTP (WhatsApp e SMS) — **feito só o simulador** (dev/testes); o real depende do ponto em aberto 1. O módulo se recusa a subir sem `OtpProvider=simulated`.
- [x] BE login de demonstração só existe em Development (`/api/v1/dev/*`)
- [ ] FE telas de login — **feito:** Portal do Parceiro (web) e App MAWI (`apps/mobile`, token no SecureStore) com "Aparelhos conectados"/"Sair" no portal. **Falta:** app do Parceiro (depois da SPEC-SEL-001, que dá loja à conta), app do Entregador e backoffice.
- [x] QA testes da seção 7 — 16 unitários, 11 de integração (CA-IDN-01..08), 4 Vitest do `AuthSession`, 2 E2E Playwright (`e2e/tests/phone-login.spec.ts`), fluxo Maestro (`apps/mobile/.maestro/phone-login.yaml`, ainda não executado)
- [ ] Login com Google e Apple — não feito nesta entrega

## 9. Pontos em aberto (decisão do dono do produto)
1. **Provedor de SMS** (Zenvia, Twilio, AWS SNS...) e conta Meta Business para o OTP por WhatsApp. Custos por mensagem entram no estudo de preço (F0-PR-03).
2. Pedir **e-mail** no cadastro ou só depois (recibos)? Proposta: opcional.

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-14 | 0.1 | Rascunho inicial | Claude |
| 2026-12-14 | 1.0 | Aprovada pelo dono do produto; pontos em aberto seguem pendentes sem bloquear o início | Dono do produto |
| 2026-12-14 | 1.1 | Implementação parcial (ver §8). Na web o token de renovação fica no `localStorage` de forma **provisória**, até o portal ter BFF com cookie httpOnly. | Claude |
