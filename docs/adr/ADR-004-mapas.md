# ADR-004 — Mapas, geocodificação e rotas

Status: Proposta
Data: 2026-12-14

## Contexto
Usos: geocodificar endereços (com CEP brasileiro), autocompletar endereço, mostrar mapas (loja, acompanhamento do pedido, áreas de entrega desenhadas), calcular distância e tempo por rota (frete e prazo), navegação do entregador. O custo por chamada é relevante numa operação de margem fina.

## Opções consideradas
| Opção | Prós | Contras |
|---|---|---|
| Google Maps Platform | Melhor qualidade de endereço e rota no Brasil; Places para autocompletar | Mais caro em volume; termos restringem guardar resultados e misturar com outros mapas |
| Mapbox | Mapas bonitos e customizáveis, SDK mobile bom, preço competitivo | Geocodificação de endereço brasileiro menos precisa em cidades menores (testar na cidade piloto) |
| **OpenStreetMap + serviços próprios** (tiles, Nominatim/Photon, OSRM/Valhalla) | Custo variável quase zero; sem restrição de cache | Operação própria; qualidade do endereço depende do mapeamento da cidade |
| Híbrido | Usa o melhor de cada um por função | Mais adaptadores |

## Decisão (proposta)
**Híbrido atrás de portas** (`IGeocoder`, `IRouteService`, `IMapTiles`):
- **Geocodificação e autocompletar:** Google (qualidade do endereço é crítica para a entrega), com o CEP resolvido antes por base de CEP para reduzir chamadas.
- **Distância e tempo para frete:** OSRM próprio com dados do OpenStreetMap (chamado em todo carrinho; custo zero por chamada), calibrado contra amostras do Google na cidade piloto.
- **Mapas na tela:** Mapbox ou tiles OSM (decidir pela qualidade visual e pelo preço na F1).
- **Navegação do entregador:** abrir o app de navegação do aparelho (Google Maps ou Waze) por deep link.

Validar na F1 com 200 endereços reais da cidade piloto: taxa de acerto da geocodificação e erro médio de tempo da rota.

## Consequências
- Respeitar os termos de cada provedor (o resultado do Google não pode alimentar um mapa de outro provedor sem permissão; guardar só o que os termos permitirem). O ponto confirmado pelo usuário no mapa é dado nosso.
- OSRM exige atualização periódica dos dados OSM da região (rotina mensal).
