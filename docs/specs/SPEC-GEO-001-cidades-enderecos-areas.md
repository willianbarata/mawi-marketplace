# SPEC-GEO-001 — Cidades atendidas, endereços e áreas de entrega

Status: Aprovada (dono do produto, 2026-12-14)
Módulo: `geo` · Fase: F1 (F1-BE-03, F1-APP-01, F1-WEB-01, F1-WEB-02) · Autor: Claude · Data: 2026-12-14
Specs relacionadas: [docs/20 §20.3](../20-nucleo.md), [ADR-004](../adr/ADR-004-mapas.md), [SPEC-SEL-001](SPEC-SEL-001-cadastro-de-loja.md)

## 1. Contexto e problema
O MAWI é local: começa numa cidade piloto e cresce cidade a cidade. Precisamos saber em que cidade o usuário está, onde ele quer receber e se a loja entrega lá. Endereço errado é a principal causa de atraso e cancelamento em delivery.

## 2. Histórias de usuário
- Como **consumidor**, quero que o app descubra minha cidade e me diga se o MAWI já chegou, para não perder tempo.
- Como **consumidor**, quero salvar endereços (casa, trabalho) confirmando o ponto no mapa, para o entregador achar.
- Como **lojista**, quero desenhar minha área de entrega no mapa (ou por raio, ou por bairros) com taxa e tempo por faixa, para cobrar certo.
- Como **gestor de cidade**, quero abrir, pausar e configurar a cidade, para controlar o lançamento.

## 3. Regras de negócio
- RN-GEO-01: Pedido só é aceito se o endereço estiver dentro da área de entrega da loja (ou for retirada).
- RN-GEO-02: Anúncio do Desapega mostra o **bairro**, nunca a coordenada exata; distância arredondada.
- RN-GEO-03: Cidade em **pré-lançamento** aceita cadastro de lojas, mas não aparece para consumidores. Estados: Pré-lançamento → Aberta ↔ Pausada.
- RN-GEO-04: Endereço salvo exige confirmação do ponto no mapa; mover o pino mais de 300 m do ponto geocodificado pede confirmação extra.
- RN-GEO-05: Área de entrega da loja = até 5 faixas (raio em km **ou** polígono **ou** lista de bairros), cada uma com taxa (centavos) e tempo estimado. A faixa mais barata que contém o endereço vale.
- RN-GEO-06: Usuário em cidade não atendida pode deixar o contato ("avise-me quando chegar") — com consentimento explícito.
- RN-GEO-07: O CEP é resolvido por base própria/pública antes de chamar o geocodificador pago.

## 4. Critérios de aceite
- CA-GEO-01: **Dado** um endereço fora de todas as faixas da loja, **quando** o consumidor abre a loja, **então** ela aparece como "não entrega no seu endereço" e não aceita o carrinho.
- CA-GEO-02: **Dado** uma loja com faixa 0–3 km (R$ 5) e 3–6 km (R$ 8), **quando** o endereço está a 4 km, **então** a taxa é R$ 8,00.
- CA-GEO-03: **Dado** uma cidade em pré-lançamento, **quando** um consumidor da cidade abre o app, **então** vê "O MAWI ainda não chegou na sua cidade" e o botão "Avise-me".
- CA-GEO-04: **Dado** um polígono desenhado pela loja, **quando** um endereço está dentro dele, **então** a consulta usa índice espacial (GiST) e responde em menos de 50 ms com 10 mil lojas.
- CA-GEO-05: **Dado** um endereço salvo, **quando** outro usuário tenta lê-lo, **então** recebe 404.

## 5. Fora do escopo
- Cálculo de rota real (tempo de moto) — F2, com OSRM (ADR-004); na F1 a distância é em linha reta.
- Mapa do entregador e rastreio — F2/F5.

## 6. Plano técnico
### 6.1 Domínio
- `ServiceCity` (raiz): nome, UF, código IBGE, status, verticais ativas, fuso, parâmetros (horário de bebidas, pedido mínimo padrão).
- `Address` (raiz, dono = conta): apelido, logradouro, número, complemento, referência, bairro, CEP, cidade, `Point` (PostGIS geography).
- `DeliveryZone` (da loja): faixas com `Geometry` (círculo materializado como polígono, polígono ou união de bairros), taxa, tempo.
- `Neighborhood`: polígonos dos bairros por cidade (importados do IBGE/OSM, editáveis no backoffice).
### 6.2 Aplicação
`ResolveCity(lat,lng)`, `SaveAddress`, `ListAddresses`, `DeleteAddress`, `GeocodeAddress`, `AutocompleteAddress`; loja: `SetDeliveryZones`; operador: `CreateCity`, `OpenCity`, `PauseCity`, `ImportNeighborhoods`; consulta `QuoteDelivery(sellerId, addressId)`.
### 6.3 API
| Método | Rota | Permissão | Resposta |
|---|---|---|---|
| GET | `/api/v1/public/cities/resolve?lat=&lng=` | anônimo | 200 `{ city, served }` (`city` nulo = sem cidade cadastrada) |
| GET | `/api/v1/public/cities` | anônimo | 200 cidades abertas (para escolher sem localização) |
| POST | `/api/v1/public/waitlist` | anônimo (consentimento) | 202 `{ optOutToken }` — `cityId` opcional (v1.1) |
| DELETE | `/api/v1/public/waitlist/{token}` | anônimo | 204 (sair da lista) |
| GET/POST | `/api/v1/me/addresses` | autenticado | 200/201 |
| DELETE | `/api/v1/me/addresses/{id}` | autenticado (dono) | 204/404 |
| GET | `/api/v1/me/addresses/{id}/quote?sellerId=` | autenticado (dono) | 200 `{ delivers, feeCents, etaMinutes, distanceMeters }` |
| GET | `/api/v1/geo/autocomplete?q=` · `/api/v1/geo/cep/{cep}` · `/api/v1/geo/cities/{id}/neighborhoods` | autenticado | 200 |
| GET/PUT | `/api/v1/seller/delivery-zones` | membro lê; dono/gerente grava | 200/204 |
| GET/POST | `/api/v1/admin/cities` | `geo.manage` | 200/201 |
| POST | `/api/v1/admin/cities/{id}/open` · `/pause` | `geo.manage` | 204/409 |
| PUT | `/api/v1/admin/cities/{id}/neighborhoods` | `geo.manage` | 200 (GeoJSON; atualiza pelo nome) |
### 6.4 Banco
Schema `geo`: `cities`, `neighborhoods` (GiST), `addresses` (dono `account_id`, GiST), `delivery_zones` (dono `seller_id`, GiST), `waitlist`. PostGIS já instalado na F0.
### 6.5 Integrações e eventos
Portas `IGeocoder` e `IAddressAutocomplete` (Google, ADR-004 proposto) e `ICepLookup`; cache de geocodificação por 30 dias.
### 6.6 Frontend
App MAWI: primeira abertura pede localização (ou escolher cidade), tela "cidade não atendida", tela de endereços com mapa e pino. Portal do Parceiro: editor de áreas (raio, polígono, bairros). Backoffice: cidades e bairros.
### 6.7 Segurança e LGPD
Localização é dado pessoal: pedir permissão com finalidade clara; não guardar trajetória do consumidor. Lista de espera só com consentimento e opção de sair.
### 6.8 Observabilidade
Chamadas pagas de geocodificação por dia (alerta de custo), taxa de "endereço fora da área".

## 7. Plano de testes
| CA | Tipo | Nome do teste |
|---|---|---|
| CA-GEO-01, 02, 04 | Integração (PostGIS real) | `CA_GEO_0x_...` |
| CA-GEO-03 | E2E app (Maestro) e web | `cidade-nao-atendida` |
| CA-GEO-05 | Integração | `CA_GEO_05_...` |

## 8. Tarefas
- [x] BE módulo `geo` + importação de bairros (GeoJSON) — bairros da cidade piloto aguardam F0-PR-02
- [ ] BE adaptadores Google (geocodificação/autocompletar) e CEP — **aguardam o ADR-004**; hoje há adaptadores simulados
- [x] FE localização, endereços e cidade não atendida (app; na web do consumidor entra com a home web)
- [x] FE editor de áreas no portal; cidades no backoffice
- [x] QA testes da seção 7 (integração e E2E web) — Maestro e validação de 200 endereços reais pendentes

## 9. Pontos em aberto
1. **Aprovar o ADR-004** (Google para endereço, OSRM para rota, mapa na tela Mapbox ou OSM) — custo do Google entra no estudo de preço.
2. Cidade piloto (F0-PR-02) para importar os bairros.

## 9.1 Notas da implementação (v1.1)
- **Mapas simulados:** sem ADR-004 aprovado nem cidade piloto, `IGeocoder`, `IAddressAutocomplete` e `ICepLookup` usam `SimulatedMaps` (ruas fictícias da "Cidade Exemplo"/SP). As coordenadas de demonstração (-22,32; -49,07) caem sobre Bauru (SP) no mapa real: são só ilustrativas. `Geo:Provider` diferente de `simulated` falha ao subir.
- **Cache de geocodificação:** tabela `geo.geocode_cache` (30 dias), chave = hash SHA-256 do endereço normalizado (o texto não fica guardado); guarda também o "não achou".
- **Faixas:** cada faixa vira `MultiPolygon` SRID 4326 em `geo.delivery_bands` com índice GiST (círculo com 64 lados; bairros unidos). A tabela leva `seller_id` para a busca "quem entrega aqui" ir direto ao índice. Distância e raio em linha reta (haversine).
- **Lista de espera:** rota `POST /public/waitlist` com `cityId` opcional (quem está numa cidade sem cadastro também se inscreve, com nome/UF); mesma pessoa + cidade não duplica; sair por `DELETE /public/waitlist/{token}`, que não revela se o token existia.
- **Endereço:** o servidor geocodifica o texto; pino a mais de 300 m pede `confirmFarPin` (erro `geo.pin_far`). Até 20 endereços por conta. A cidade do endereço é guardada quando o ponto cai numa cidade cadastrada.
- **RN-SEL-08 ligada:** a vitrine pública (`/public/sellers/{slug}`) só mostra loja aprovada cuja cidade (nome/UF do endereço) está **aberta**.
- **Auditoria:** cidade cadastrada/aberta/pausada, bairros importados e "área de entrega alterada" (resumo das faixas antes/depois) entram na trilha (SPEC-AUD-001).
- **Telas:** mapa com Leaflet direto (BSD-2; `react-leaflet` tem licença Hippocratic). Tiles do OSM em desenvolvimento (`NEXT_PUBLIC_MAP_TILES_URL` troca). No app, a localização usa `expo-location`; **o mapa para arrastar o pino no app ficou para depois** (exige `react-native-maps` e build nativo): o ponto vem do CEP ou da localização do aparelho, com a confirmação de 300 m no servidor.
- **CA-GEO-01:** a cotação devolve `delivers=false`; "não aceita o carrinho" depende do carrinho (SPEC de pedidos, F2).
- **CA-GEO-03:** coberto por `CA_GEO_03_...` (pré-lançamento → `served=false`) e pelo E2E web `cidade-nao-atendida` (localização fora de cidade cadastrada). Maestro pendente.
- **CA-GEO-04:** o teste cria 10 mil faixas, confere no `EXPLAIN` o índice `ix_delivery_bands_area` e mede menos de 50 ms.
- **Demonstração:** a "Cidade Exemplo" nasce aberta com 4 bairros fictícios e cada loja demo com sua área; os lojistas demo entram também pelo celular (11 90000-0011 a 0014).

## 10. Histórico de alterações
| Data | Versão | Mudança | Autor |
|---|---|---|---|
| 2026-12-14 | 0.1 | Rascunho inicial | Claude |
| 2026-12-14 | 1.0 | Aprovada pelo dono do produto; pontos em aberto seguem pendentes sem bloquear o início | Dono do produto |
| 2026-12-14 | 1.1 | Implementada (F1): rotas reais na §6.3, notas da implementação (§9.1), mapas simulados até o ADR-004, pino arrastável no app adiado | Claude |
