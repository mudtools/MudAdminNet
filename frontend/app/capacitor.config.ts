import type { CapacitorConfig } from '@capacitor/cli';

import process from 'node:process';

import { loadEnv } from 'vite';

// 应用名称唯一来源为 app/.env 的 VITE_APP_TITLE，避免与 H5 标题、品牌常量三处各写一份
const appName = loadEnv('production', process.cwd(), 'VITE_').VITE_APP_TITLE;
if (!appName) {
  throw new Error('缺少 VITE_APP_TITLE：请在 app/.env 内配置应用名称。');
}

const config: CapacitorConfig = {
  android: {
    allowMixedContent: false,
  },
  appId: 'net.mudadmin.app',
  appName,
  backgroundColor: '#f7f8fa',
  ios: {
    contentInset: 'never',
  },
  loggingBehavior: 'none',
  plugins: {
    CapacitorHttp: {
      enabled: false,
    },
    PushNotifications: {
      presentationOptions: ['badge', 'sound', 'alert'],
    },
  },
  server: {
    androidScheme: 'https',
    cleartext: false,
    hostname: 'localhost',
  },
  webDir: 'dist/app',
};

export default config;
