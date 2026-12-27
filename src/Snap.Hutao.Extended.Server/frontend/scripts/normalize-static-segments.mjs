import { copyFileSync, existsSync, readFileSync, readdirSync } from 'node:fs';
import { join, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

// Next's static client requests dotted segment keys. On Windows the exporter
// sometimes writes them as nested directories. Preserve both URL forms.
const out = fileURLToPath(new URL('../out/', import.meta.url));
let copied = 0;
for (const path of readdirSync(out, { recursive: true })) {
  if (!path.endsWith('.txt')) continue;

  const parts = path.split(sep);
  const first = parts.findIndex(part => part.startsWith('__next.'));
  if (first < 0 || first === parts.length - 1) continue;

  const source = join(out, path);
  const target = join(out, ...parts.slice(0, first), parts.slice(first).join('.'));
  if (existsSync(target)) {
    if (!readFileSync(target).equals(readFileSync(source))) {
      throw new Error('Conflicting static route segment at ' + target);
    }
    continue;
  }
  copyFileSync(source, target);
  copied++;
}
console.log('Static route segment aliases created:', copied);
