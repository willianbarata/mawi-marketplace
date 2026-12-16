# ADR-003 — Motor de busca

Status: Aceita (dono do produto, 2026-12-15)
Data: 2026-12-14 · Aprovada: 2026-12-15

## Contexto
A busca é o coração do Desapega e de Lojas: texto com erro de digitação ("iphne"), facetas por atributo da categoria, filtro por distância, ordenação mista (relevância, distância, reputação, destaque pago), autocompletar e alertas de busca salva. No MAWI Gestão, a busca em PostgreSQL ficou no limite com 100 mil itens (ADR-009 de lá). O marketplace terá todos os anúncios e produtos da cidade num só índice.

## Opções consideradas
| Opção | Prós | Contras | Licença |
|---|---|---|---|
| PostgreSQL (`pg_trgm` + `tsvector` + PostGIS) | Nada novo para operar | Tolerância a erro e facetas dinâmicas fracas; concorre com as transações | — |
| **Meilisearch** | Muito simples, tolerância a erro boa por padrão, facetas, filtro geográfico, rápido | Cluster e alta disponibilidade mais limitados na versão aberta | MIT (núcleo) |
| **Typesense** | Simples, tolerância a erro, facetas, geo, cluster com Raft na versão aberta | Comunidade menor | GPL-3.0 (servidor usado como serviço, sem distribuir o código — confirmar com o jurídico) |
| OpenSearch | Muito poderoso, escala grande, agregações | Operação pesada para o tamanho do time | Apache-2.0 |

## Decisão (proposta)
**Typesense**, pelo cluster com alta disponibilidade na versão aberta, mantendo **Meilisearch** como alternativa equivalente. A escolha final sai de uma prova de conceito na F0 com 200 mil documentos sintéticos (anúncios + produtos) medindo: relevância com erros de digitação em português, filtro por raio, facetas e tempo p95.

Porta `ISearchIndex` no módulo `search`; indexação por eventos com Outbox; reconstrução completa do índice a partir do PostgreSQL por comando.

## Consequências
- Mais um serviço na infra (contêiner próprio ou serviço gerenciado do fornecedor).
- Consistência eventual: um anúncio aparece na busca em segundos, não na hora; a tela de "meus anúncios" lê do banco.
- Revisar ao passar de 5 milhões de documentos ou em multicidades com necessidades de agregação complexas.
