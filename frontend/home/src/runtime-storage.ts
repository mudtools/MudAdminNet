import type { RuntimeStorage } from '@mud/core';

import SecureLS from 'secure-ls';

import { BIZ_NAMESPACE } from './config';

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

function createProductionStorage(): RuntimeStorage {
  const secret = import.meta.env.VITE_BIZ_STORE_SECURE_KEY;
  if (!secret || secret.length < 32) {
    throw new Error(
      'VITE_BIZ_STORE_SECURE_KEY must be at least 32 bytes in production',
    );
  }

  const secureLS = new SecureLSConstructor({
    encodingType: 'aes',
    encryptionNamespace: BIZ_NAMESPACE,
    encryptionSecret: secret,
    isCompression: true,
  });
  return secureLS.storage;
}

/** 开发环境使用浏览器存储；生产会话与 stores 使用独立 namespace 加密存储。 */
export const appStorage: RuntimeStorage = import.meta.env.DEV
  ? localStorage
  : createProductionStorage();
