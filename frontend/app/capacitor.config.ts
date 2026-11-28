import type { CapacitorConfig } from '@capacitor/cli';

const config: CapacitorConfig = {
  android: {
    allowMixedContent: false,
  },
  appId: 'net.mudadmin.app',
  appName: 'MudAdmin.net APP端',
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
