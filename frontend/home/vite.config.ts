import { resolve } from 'node:path';

import { defineConfig } from '@vben/vite-config';

export default defineConfig(async () => {
  return {
    application: {
      // 业务端无 src/styles/global，关闭全局 scss 注入
      injectGlobalScss: false,
      // 业务端不引 vxe-table，关闭其懒加载插件
      vxeTableLazyImport: false,
      // 业务端不消费 window._VBEN_ADMIN_PRO_APP_CONF_
      extraAppConfig: false,
      archiver: false,
      license: false,
      print: false,
      html: true,
      i18n: true,
      injectAppLoading: true,
      injectMetadata: true,
      // 业务端按组件族拆分 antd，避免 table/表单扩展进入首屏 preload
      codeSplittingProfile: 'biz',
      tailwindReference: '@mud/styles/design/theme.css',
    },
    vite: {
      optimizeDeps: {
        // AI 对话图表：提前预构建，避免首次展开图表时二次预构建刷新页面
        include: ['mermaid'],
      },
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
        proxy: {
          // 统一走 /dev-api 前缀；必须剥离前缀后再转发（业务端 runtime 的 apiBaseUrl 为 /dev-api）
          '/dev-api': {
            changeOrigin: true,
            rewrite: (path) => path.replace(/^\/dev-api/, ''),
            target: 'http://127.0.0.1:5000',
            ws: true,
          },
        },
      },
    },
  };
});
