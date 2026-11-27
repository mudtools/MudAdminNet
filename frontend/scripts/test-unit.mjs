import { spawn } from 'node:child_process';

const child = spawn('pnpm', ['-r', '--if-present', 'test:unit'], {
  env: { ...process.env, TZ: 'UTC' },
  shell: true,
  stdio: 'inherit',
});

child.on('error', (error) => {
  console.error(error);
  process.exitCode = 1;
});

child.on('close', (code) => {
  process.exitCode = code ?? 1;
});
