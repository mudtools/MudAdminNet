import type { RuntimeStorage } from '@mud/core';

import SecureLS from 'secure-ls';

export function resolveAppNamespace() {
  const env = import.meta.env.PROD ? 'prod' : 'dev';
  const appVersion = import.meta.env.VITE_APP_VERSION;
  return `${import.meta.env.VITE_APP_NAMESPACE}-${appVersion}-${env}`;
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

const secureLS = new SecureLSConstructor({
  encodingType: 'aes',
  encryptionNamespace: appNamespace,
  encryptionSecret: import.meta.env.VITE_APP_STORE_SECURE_KEY,
  isCompression: true,
});

export const appStorage = import.meta.env.DEV ? localStorage : secureLS.storage;
