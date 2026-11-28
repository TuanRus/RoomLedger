// Kiểm tra environment.production.ts trước khi build/deploy production:
// userPoolId và clientId không được để trống hoặc còn giá trị mẫu "YOUR_*".
import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const file = resolve(dirname(fileURLToPath(import.meta.url)), '../src/environments/environment.production.ts');
const source = readFileSync(file, 'utf8');

const problems = [];
for (const key of ['userPoolId', 'clientId']) {
  const match = source.match(new RegExp(`${key}\\s*:\\s*['"\`]([^'"\`]*)['"\`]`));
  const value = match ? match[1].trim() : '';
  if (value === '' || value.startsWith('YOUR_')) {
    problems.push(`cognito.${key} = '${value}'`);
  }
}

if (problems.length > 0) {
  console.error('\n[check-env] environment.production.ts still has placeholder/empty Cognito values:');
  problems.forEach((p) => console.error(`  - ${p}`));
  console.error(
    '\nSet them from the outputs UsersPoolId / UsersClientId of stack roomledger-{stage}-auth,' +
      '\nthen run the production build again. Shipping placeholders would make sign-in fail silently.\n',
  );
  process.exit(1);
}
console.log('[check-env] environment.production.ts OK');
