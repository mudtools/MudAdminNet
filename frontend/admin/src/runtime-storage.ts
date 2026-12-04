import type { RuntimeStorage } from '@mud/core';

import { createAppNamespace, resolveAppEnvironment } from '@mud/core';
import SecureLS from 'secure-ls';

export function resolveAppNamespace() {
  return createAppNamespace(
    import.meta.env.VITE_APP_NAMESPACE,
    import.meta.env.VITE_APP_VERSION,
    resolveAppEnvironment(import.meta.env.PROD, import.meta.env.MODE),
  );
}

export const appNamespace = resolveAppNamespace();

type SecureLSStorage = {
  storage: RuntimeStorage;
};

type SecureLSCtor = new (config?: {
  encodingType?: string;
  encryptionNamespace?: string;
  encryptionSecret?: string;
  isCompression?: boolean;
}) => SecureLSStorage;

const secureLSModule = SecureLS as unknown as {
  default?: SecureLSCtor;
  SecureLS?: SecureLSCtor;
};

const SecureLSConstructor =
  secureLSModule.default ??
  secureLSModule.SecureLS ??
  (SecureLS as unknown as SecureLSCtor);

/** 生产要求显式注入 ≥32 字节存储密钥：缺省或过短直接拒绝启动，避免静默明文落盘。 */
function createProductionStorage(): RuntimeStorage {
  const secret = import.meta.env.VITE_APP_STORE_SECURE_KEY;
  if (!secret || secret.length < 32) {
    throw new Error('生产环境必须注入至少 32 字节的 VITE_APP_STORE_SECURE_KEY');
  }
  return new SecureLSConstructor({
    encodingType: 'aes',
    encryptionNamespace: appNamespace,
    encryptionSecret: secret,
    isCompression: true,
  }).storage;
}

export const appStorage = import.meta.env.DEV
  ? localStorage
  : createProductionStorage();
