import Vue from '@vitejs/plugin-vue';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  plugins: [Vue()],
  test: {
    css: true,
    environment: 'happy-dom',
    include: ['src/**/*.{test,spec}.ts'],
  },
});
