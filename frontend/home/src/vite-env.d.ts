/// <reference types="vite/client" />

declare global {
  interface ImportMetaEnv {
    /** 由 @vben/vite-config 的 inject-metadata 从 package.json 注入 */
    readonly VITE_APP_VERSION: string;
    /** 存储与缓存命名空间，来自 .env 的 VITE_APP_NAMESPACE */
    readonly VITE_APP_NAMESPACE: string;
    readonly VITE_BIZ_API_URL?: string;
    readonly VITE_BIZ_ENABLE_ENCRYPT?: string;
    readonly VITE_BIZ_SSE_ENABLE?: string;
    readonly VITE_BIZ_RSA_PUBLIC_KEY?: string;
    readonly VITE_BIZ_RSA_PRIVATE_KEY?: string;
    readonly VITE_BIZ_STORE_SECURE_KEY?: string;
    readonly VITE_BIZ_ADMIN_ENTRY_URL?: string;
    readonly VITE_BIZ_APP_ENTRY_URL?: string;
  }

  interface ImportMeta {
    readonly env: ImportMetaEnv;
  }
}

export {};
