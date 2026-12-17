import { defineConfig, devices } from '@playwright/test';

/**
 * E2E dos fluxos críticos (docs/60). Sobe a API, o Portal do Parceiro, o Backoffice e o App MAWI (web) se não estiverem no ar.
 * Pré-requisitos: docker compose up, `-- migrate` e `-- seed-demo` (README).
 */
export default defineConfig({
  testDir: './tests',
  timeout: 120_000,
  expect: { timeout: 15_000 },
  workers: 2,
  retries: process.env.CI ? 2 : 0,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: { baseURL: 'http://localhost:3101', trace: 'retain-on-failure', locale: 'pt-BR', timezoneId: 'America/Sao_Paulo' },
  projects: [
    { name: 'mobile', use: { ...devices['iPhone 13'], browserName: 'webkit' } },
    { name: 'desktop', use: { ...devices['Desktop Chrome'] } },
  ],
  webServer: [
    {
      command: 'dotnet run --project ../backend/src/Host/Mawi.Market.Api --launch-profile api',
      url: 'http://localhost:5180/health/ready',
      reuseExistingServer: true,
      timeout: 180_000,
    },
    {
      command: 'pnpm --filter @mawi-market/web dev',
      cwd: '..',
      url: 'http://localhost:3100',
      reuseExistingServer: true,
      timeout: 180_000,
    },
    {
      command: 'pnpm --filter @mawi-market/partner-web dev',
      cwd: '..',
      url: 'http://localhost:3101',
      reuseExistingServer: true,
      timeout: 180_000,
    },
    {
      command: 'pnpm --filter @mawi-market/backoffice dev',
      cwd: '..',
      url: 'http://localhost:3102',
      reuseExistingServer: true,
      timeout: 180_000,
    },
    {
      command: 'node ../../node_modules/expo/bin/cli start --web --port 8082',
      cwd: '../apps/mobile',
      url: 'http://localhost:8082',
      reuseExistingServer: true,
      timeout: 240_000,
    },
    {
      command: 'node ../../node_modules/expo/bin/cli start --web --port 8083',
      cwd: '../apps/courier',
      url: 'http://localhost:8083',
      reuseExistingServer: true,
      timeout: 240_000,
    },
  ],
});
