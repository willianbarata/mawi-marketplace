import { defineConfig } from 'orval';

// Gera tipos, funções e hooks TanStack Query a partir do OpenAPI da API.
// Atualizar: com a API rodando, `pnpm --filter @mawi-market/api-client openapi` e depois `generate`.
export default defineConfig({
  market: {
    input: { target: './openapi.json' },
    output: {
      mode: 'tags-split',
      target: './src/generated/endpoints',
      schemas: './src/generated/model',
      client: 'react-query',
      httpClient: 'fetch',
      clean: true,
      override: {
        mutator: { path: './src/http.ts', name: 'marketFetch' },
        query: { useQuery: true, useMutation: true, signal: true },
      },
    },
  },
});
