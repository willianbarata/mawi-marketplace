import path from 'node:path';
import type { NextConfig } from 'next';

const config: NextConfig = {
  // Imagem Docker enxuta (ver docs/deploy/easypanel.md). A raiz do monorepo entra no rastreio de arquivos.
  output: 'standalone',
  outputFileTracingRoot: path.join(__dirname, '../..'),
  reactStrictMode: true,
  transpilePackages: ['@mawi-market/api-client', '@mawi-market/domain-ts', '@mawi-market/i18n', '@mawi-market/tokens', '@mawi-market/ui'],
};

export default config;
