import { resolve } from 'node:path';

import tailwindcss from '@tailwindcss/vite';
import Vue from '@vitejs/plugin-vue';
import { defineConfig } from 'vite';

export default defineConfig(({ command }) => ({
  base: command === 'build' ? '/biz/' : '/',
  plugins: [Vue(), tailwindcss()],
  resolve: {
    alias: {
      '@': resolve(import.meta.dirname, 'src'),
      crypto: resolve(
        import.meta.dirname,
        '../internal/vite-config/src/shims/crypto.ts',
      ),
    },
  },
  server: {
    host: true,
    port: 5667,
    proxy: {
      '/dev-api': {
        changeOrigin: true,
        rewrite: (path) => path.replace(/^\/dev-api/, ''),
        target: 'http://127.0.0.1:5000',
        ws: true,
      },
    },
  },
  build: {
    outDir: 'dist',
    emptyOutDir: true,
    target: 'es2022',
    chunkSizeWarningLimit: 2000,
  },
}));
