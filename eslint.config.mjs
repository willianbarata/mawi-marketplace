// Configuração ESLint compartilhada (flat config). Design system: docs/50 §3.
import js from '@eslint/js';
import tseslint from 'typescript-eslint';
import reactHooks from 'eslint-plugin-react-hooks';

export default tseslint.config(
  { ignores: ['**/.expo/**', '**/babel.config.js', '**/metro.config.js', 'backend/**', '**/dist/**', '**/.next/**', '**/node_modules/**', '**/coverage/**', '**/generated/**', '**/next-env.d.ts'] },
  js.configs.recommended,
  ...tseslint.configs.recommended,
  {
    plugins: { 'react-hooks': reactHooks },
    rules: {
      ...reactHooks.configs.recommended.rules,
      '@typescript-eslint/no-explicit-any': 'error',
      '@typescript-eslint/no-unused-vars': ['error', { argsIgnorePattern: '^_' }],
      // Nada de cores hexadecimais soltas: use tokens (docs/50 §3).
      'no-restricted-syntax': [
        'error',
        {
          selector: "Literal[value=/^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$/]",
          message: 'Use os tokens de @mawi-market/tokens em vez de cores hexadecimais.',
        },
      ],
    },
  },
  {
    // Os tokens são o único lugar onde cores literais são definidas.
    files: ['packages/tokens/src/**', '**/*.test.ts', '**/*.test.tsx'],
    rules: { 'no-restricted-syntax': 'off' },
  },
);
