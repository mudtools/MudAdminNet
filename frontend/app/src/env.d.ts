/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_API_BASE_URL?: string;
  readonly VITE_API_ENCRYPT?: string;
  readonly VITE_APP_VERSION?: string;
  readonly VITE_RSA_PRIVATE_KEY?: string;
  readonly VITE_RSA_PUBLIC_KEY?: string;
  readonly VITE_SSE_ENABLED?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
