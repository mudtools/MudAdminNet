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
  },
  plugins: [Vue(), VueJsx()],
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
          // 与 admin/app 同款：happy-dom v20+ 默认禁用脚本执行，测试里按成功处理
          handleDisabledFileLoadingAsSuccess: true,
        },
      },
    },
    exclude: [
      ...configDefaults.exclude,
      '**/e2e/**',
      '**/dist/**',
      '**/node_modules/**',
    ],
  },
});
