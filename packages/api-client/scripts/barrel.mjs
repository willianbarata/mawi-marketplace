// Gera src/generated/index.ts reexportando endpoints e modelos do orval (modo tags-split).
import { readdirSync, statSync, writeFileSync, existsSync } from 'node:fs';
import { join, relative } from 'node:path';

const root = new URL('../src/generated/', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1');
const files = [];
const walk = (dir) => {
  for (const name of readdirSync(dir)) {
    const full = join(dir, name);
    if (statSync(full).isDirectory()) walk(full);
    else if (name.endsWith('.ts') && name !== 'index.ts' && !name.endsWith('.msw.ts')) files.push(full);
  }
};
for (const sub of ['endpoints', 'model']) if (existsSync(join(root, sub))) walk(join(root, sub));
const lines = files.map((f) => `export * from './${relative(root, f).split(String.fromCharCode(92)).join('/').replace(/\.ts$/, '')}';`);
writeFileSync(join(root, 'index.ts'), `// Gerado por scripts/barrel.mjs — não editar.\n${lines.sort().join('\n')}\n`);
console.log(`barrel: ${lines.length} arquivos`);
