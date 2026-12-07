import { resolve } from 'node:path';

import { defineConfig } from '@vben/vite-config';

// 自行取消注释来启用按需导入功能
// import { AntdvNextResolver } from '@antdv-next/auto-import-resolver'
// import Components from 'unplugin-vue-components/vite';

export default defineConfig(async () => {
  return {
    application: {
      tailwindReference: '@mud/styles/design/theme.css',
    },
    vite: {
      optimizeDeps: {
        // AI 对话图表：提前预构建，避免首次展开图表时二次预构建刷新页面
        include: ['mermaid'],
      },
      plugins: [
        // Components({
        //   dirs: [], // 默认会导入src/components目录下所有组件 不需要
        //   dts: './types/components.d.ts', // 输出类型文件
        //   resolvers: [
        //     AntdvNextResolver({
        //       // 需要排除Button组件 全局已经默认导入了
        //       exclude: ['Button'],
        //     }),
        //   ],
        // }),
      ],
      resolve: {
        alias: {
          '@': resolve(import.meta.dirname, 'src'),
          // sm-crypto 的 rng.js 在 Node 环境 require('crypto') 兜底,浏览器端实际走 window.crypto,
          // 用浏览器 shim 替换,消除 "Module crypto has been externalized" 打包警告
          crypto: resolve(
            import.meta.dirname,
            '../internal/vite-config/src/shims/crypto.ts',
          ),
        },
      },
      server: {
        proxy: {
          // 统一走 /dev-api 前缀（含 /ai 对话与 SSE 流式端点，避免与静态资源路径冲突）
          '/dev-api': {
            changeOrigin: true,
            rewrite: (path) => path.replace(/^\/dev-api/, ''),
            // 联调 .NET 后端（MudAdmin.Api 监听 5000）
            target: 'http://127.0.0.1:5000',
            ws: true,
          },
        },
      },
    },
  };
});
