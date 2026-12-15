import type { NextConfig } from 'next';

const config: NextConfig = {
  reactStrictMode: true,
  transpilePackages: ['@mawi-market/api-client', '@mawi-market/domain-ts', '@mawi-market/i18n', '@mawi-market/tokens', '@mawi-market/ui'],
};

export default config;
