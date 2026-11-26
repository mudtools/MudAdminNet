import { resolve } from 'node:path';
import process from 'node:process';

import Vue from '@vitejs/plugin-vue';
import { defineConfig, loadEnv } from 'vite';

export function isNativeBuild(mode: string) {
  return mode === 'native';
}

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), 'VITE_');
  const nativeBuild = isNativeBuild(mode);

  return {
    base: nativeBuild ? './' : '/m/',
    build: {
      emptyOutDir: true,
      outDir: nativeBuild ? 'dist/app' : 'dist',
      target: 'es2020',
    },
    plugins: [Vue()],
    resolve: {
      alias: {
        '@': resolve(import.meta.dirname, 'src'),
      },
    },
    server: {
      host: '0.0.0.0',
      port: 5667,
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
