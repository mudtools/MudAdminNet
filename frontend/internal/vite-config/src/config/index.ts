import type { DefineConfig, VbenViteConfig } from '../typing.ts';

import { defineApplicationConfig } from './application.ts';

export { defineApplicationConfig } from './application.ts';

function defineConfig(userConfigPromise?: DefineConfig): VbenViteConfig {
  return defineApplicationConfig(userConfigPromise);
}

export { defineConfig };
