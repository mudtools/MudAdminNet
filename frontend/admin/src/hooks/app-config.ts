import type {
  ApplicationConfig,
  VbenAdminProAppConfigRaw,
} from '@/../types/global';

import { CLIENT_IDS } from '@mud/foundation';

/**
 * 由 vite-extra-app-config 注入的全局配置。
 *
 * 模块级单例：全应用只解析一次，consumers 直接引用 `appConfig`，
 * 不再各自调用工厂函数重复读取 env / window 全局变量。
 */
const rawConfig: VbenAdminProAppConfigRaw = import.meta.env.PROD
  ? window._VBEN_ADMIN_PRO_APP_CONF_
  : (import.meta.env as unknown as VbenAdminProAppConfigRaw);

export const appConfig: ApplicationConfig = {
  // 后端地址
  apiURL: rawConfig.VITE_GLOB_API_URL,
  // 客户端标识只有一个来源：@mud/foundation 的 CLIENT_IDS.admin
  clientId: CLIENT_IDS.admin,
  enableEncrypt: rawConfig.VITE_GLOB_ENABLE_ENCRYPT === 'true',
  // RSA公钥：前端只用公钥包裹 AES 会话密钥，私钥只在后端
  rsaPublicKey: rawConfig.VITE_GLOB_RSA_PUBLIC_KEY,
  // 是否开启sse
  sseEnable: rawConfig.VITE_GLOB_SSE_ENABLE === 'true',
};

/**
 * 应用版本：构建期由 `@vben/vite-config` 从 package.json 注入。
 * 缺失说明构建配置被改坏，直接拒绝启动，不再回落到 `1.0.0` 掩盖问题。
 */
export const APP_VERSION: string = (() => {
  const version = import.meta.env.VITE_APP_VERSION;
  if (!version) {
    throw new Error(
      '缺少应用版本号：应由构建期从 package.json 注入 VITE_APP_VERSION。',
    );
  }
  return version;
})();
