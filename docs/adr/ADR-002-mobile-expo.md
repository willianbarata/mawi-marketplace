# ADR-002 — Apps mobile com React Native + Expo

Status: Proposta
Data: 2026-12-14

## Contexto
São três apps nativos (MAWI, MAWI Parceiro, MAWI Entregador) para iOS e Android, com câmera, push, localização em segundo plano (entregador), mapas, deep links e atualização frequente. O time já trabalha em TypeScript, React, Zod e TanStack Query no MAWI Gestão.

## Opções consideradas
| Opção | Prós | Contras |
|---|---|---|
| **React Native + Expo** | Mesma linguagem e bibliotecas do web; compartilha `api-client`, schemas Zod, i18n e regras puras; builds na nuvem (EAS); atualização OTA de JavaScript; módulos prontos (câmera, notificações, localização, mapas) | Localização em segundo plano e som contínuo exigem configuração nativa cuidadosa; desempenho de listas grandes pede atenção |
| Flutter | Ótimo desempenho e UI consistente | Outra linguagem (Dart); nada compartilhado com o web e o backend em TS |
| Nativo (Swift + Kotlin) | Máximo controle | Três apps × duas plataformas: inviável para o time |
| PWA | Um código só | Push e segundo plano limitados no iOS; sem presença nas lojas de app; inviável para o entregador |

## Decisão
**React Native com Expo** (fluxo com *development builds*, não o Expo Go), três apps no mesmo monorepo, compartilhando pacotes com o web.

## Consequências
- `packages/ui-native` com os mesmos tokens do `packages/ui` (web).
- Testes E2E mobile com Maestro (60).
- Contas de desenvolvedor Apple e Google em nome da empresa (F0).
- Revisar se o app do entregador tiver problemas de bateria ou de localização em segundo plano que exijam módulo nativo próprio.
