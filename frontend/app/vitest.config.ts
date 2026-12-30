import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

import Vue from '@vitejs/plugin-vue';
import { configDefaults, defineConfig } from 'vitest/config';

const { version } = JSON.parse(
  readFileSync(resolve(import.meta.dirname, 'package.json'), 'utf8'),
) as { version: string };

export default defineConfig({
  // 与 vite.config.ts 保持一致：版本号只取自 package.json
  define: {
    'import.meta.env.VITE_APP_VERSION': JSON.stringify(version),
  },
  plugins: [Vue()],
  resolve: {
    alias: {
      '@': resolve(import.meta.dirname, 'src'),
    },
  },
  test: {
    css: true,
    environment: 'happy-dom',
    setupFiles: ['./src/test/vitest-setup.ts'],
    environmentOptions: {
      happyDOM: {
        settings: {
          handleDisabledFileLoadingAsSuccess: true,
        },
      },
    },
    exclude: [
      ...configDefaults.exclude,
      '**/dist/**',
      '**/node_modules/**',
      '**/.{idea,git,cache,output,temp}/**',
    ],
  },
});
