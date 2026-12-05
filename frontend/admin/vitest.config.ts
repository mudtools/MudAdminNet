import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

import Vue from '@vitejs/plugin-vue';
import VueJsx from '@vitejs/plugin-vue-jsx';
import { configDefaults, defineConfig } from 'vitest/config';

const { version } = JSON.parse(
  readFileSync(resolve(import.meta.dirname, 'package.json'), 'utf8'),
) as { version: string };

export default defineConfig({
  // 与 @vben/vite-config 的 inject-metadata 保持一致：版本号只取自 package.json
  define: {
    'import.meta.env.VITE_APP_VERSION': JSON.stringify(version),
    __VBEN_ADMIN_METADATA__: {},
  },
  plugins: [Vue(), VueJsx()],
  // 与 vite.config.ts 保持一致，否则组件内的 @/ barrel import 在测试环境解析失败
  resolve: {
    alias: {
      '@': resolve(import.meta.dirname, 'src'),
    },
  },
  test: {
    css: true,
    environment: 'happy-dom',
    setupFiles: ['./src/test/setup.ts'],
    environmentOptions: {
      happyDOM: {
        settings: {
          // happy-dom v20+ disables JS evaluation by default (security fix).
          // Treat disabled script loading as success to preserve test behavior.
          handleDisabledFileLoadingAsSuccess: true,
        },
      },
    },
    exclude: [
      ...configDefaults.exclude,
      '**/e2e/**',
      '**/dist/**',
      '**/.{idea,git,cache,output,temp}/**',
      '**/node_modules/**',
      '**/{stylelint,eslint}.config.*',
      '**/.prettierrc.*',
    ],
  },
});
