// Gera src/generated/index.ts reexportando endpoints e modelos do orval (modo tags-split).
import { readdirSync, readFileSync, statSync, writeFileSync, existsSync } from 'node:fs';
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

// Workaround para bug do OpenAPI do .NET 9 que às vezes gera "FooDto2" sem "FooDto": cria alias estável.
const modelDir = join(root, 'model');
if (existsSync(modelDir)) {
  const modelFiles = new Set(readdirSync(modelDir));
  for (const name of modelFiles) {
    if (!name.endsWith('2.ts')) continue;
    const baseFile = `${name.slice(0, -4)}.ts`;
    if (modelFiles.has(baseFile)) continue;
    const content = readFileSync(join(modelDir, name), 'utf8');
    const match = content.match(/export (?:interface|type) (\w+2)\b/);
    if (match) {
      const sym2 = match[1];
      const baseSym = sym2.slice(0, -1);
      lines.push(`export type { ${sym2} as ${baseSym} } from './model/${name.replace(/\.ts$/, '')}';`);
    }
  }
}

writeFileSync(join(root, 'index.ts'), `// Gerado por scripts/barrel.mjs — não editar.\n${lines.sort().join('\n')}\n`);
console.log(`barrel: ${lines.length} arquivos`);
