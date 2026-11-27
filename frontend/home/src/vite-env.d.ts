/// <reference types="vite/client" />

declare global {
  interface ImportMetaEnv {
    readonly VITE_BIZ_API_URL?: string;
    readonly VITE_BIZ_APP_VERSION?: string;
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
