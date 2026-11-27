/// <reference types="vite/client" />

export interface ImportMetaEnv {
  readonly BASE_URL: string;
  readonly DEV: boolean;
  readonly MODE: string;
  readonly PROD: boolean;
  readonly SSR: boolean;
  readonly VITE_API_BASE_URL?: string;
  readonly VITE_API_ENCRYPT?: string;
  readonly VITE_APP_VERSION?: string;
  readonly VITE_RSA_PRIVATE_KEY?: string;
  readonly VITE_RSA_PUBLIC_KEY?: string;
  readonly VITE_SSE_ENABLED?: string;
}
