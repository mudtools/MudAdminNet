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
    // happy-dom 环境销毁后，Vant 组件残留的延迟定时器（如占位符测量的
    // setTimeout(setHeight, 100*i)）仍会触发并读取全局 window，抛出
    // ReferenceError；该错误与断言无关、仅在环境先于定时器销毁的慢速时序
    // 下出现（本地难复现、CI 必现）。仅按栈源自 Vant 过滤这一类错误，
    // 测试代码自身抛出的同类错误不在 node_modules 内，不受影响。
    onUnhandledError(error) {
      const message = error instanceof Error ? error.message : String(error);
      if (!/^(window|document) is not defined$/.test(message)) return;
      const stack = error instanceof Error ? (error.stack ?? '') : String(error);
      if (/node_modules[/\\](vant|@vant)[/\\]/.test(stack)) return false;
    },
    exclude: [
      ...configDefaults.exclude,
      '**/dist/**',
      '**/node_modules/**',
      '**/.{idea,git,cache,output,temp}/**',
    ],
  },
});
