import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import process from 'node:process';

import Vue from '@vitejs/plugin-vue';
import { defineConfig, loadEnv } from 'vite';

const { version } = JSON.parse(
  readFileSync(resolve(import.meta.dirname, 'package.json'), 'utf8'),
) as { version: string };

export function isNativeBuild(mode: string) {
  return mode === 'native';
}

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), 'VITE_');
  const nativeBuild = isNativeBuild(mode);
  if (nativeBuild && !env.VITE_API_BASE_URL) {
    throw new Error(
      '原生构建必须通过 VITE_API_BASE_URL 注入完整 HTTPS API 地址。',
    );
  }
  if (nativeBuild && !env.VITE_API_BASE_URL?.startsWith('https://')) {
    throw new Error('原生构建的 VITE_API_BASE_URL 必须使用 HTTPS。');
  }

  return {
    base: nativeBuild ? './' : '/m/',
    build: {
      emptyOutDir: true,
      outDir: nativeBuild ? 'dist/app' : 'dist',
      target: 'es2020',
    },
    // 版本号唯一来源为 package.json；不使用 .env 里的版本副本
    define: {
      'import.meta.env.VITE_APP_VERSION': JSON.stringify(version),
    },
    optimizeDeps: {
      // AI 对话图表：提前预构建，避免首次展开图表时二次预构建刷新页面
      include: ['mermaid'],
    },
    plugins: [Vue()],
    resolve: {
      alias: {
        '@': resolve(import.meta.dirname, 'src'),
      },
    },
    server: {
      host: '0.0.0.0',
      port: 5668,
      proxy: {
        '/dev-api': {
          changeOrigin: true,
          rewrite: (path) => path.replace(/^\/dev-api/, ''),
          target: env.VITE_DEV_API_PROXY || 'http://127.0.0.1:5000',
          ws: true,
        },
      },
    },
  };
});
