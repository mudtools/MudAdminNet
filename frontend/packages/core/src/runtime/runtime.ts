import type { RuntimeHttp, RuntimeHttpOptions } from './http.js';
import type { RuntimeStorage } from './session.js';
import type { RuntimeSse } from './sse.js';

import { createConnectionId } from '../sse/index.js';
import { createRuntimeHttp } from './http.js';
import { RuntimeSession } from './session.js';
import { createRuntimeSse } from './sse.js';

export interface RuntimeOptions extends Omit<RuntimeHttpOptions, 'session'> {
  namespace: string;
  sse?: {
    enabled?: boolean;
    path?: string;
  };
  storage: RuntimeStorage;
}

export interface ApplicationRuntime extends RuntimeHttp {
  destroy: () => void;
  session: RuntimeSession;
  sse: RuntimeSse;
}

export function createRuntime(options: RuntimeOptions): ApplicationRuntime {
  const session = new RuntimeSession(options.namespace, options.storage);
  const http = createRuntimeHttp({ ...options, session });
  const sse = createRuntimeSse({
    apiBaseUrl: options.apiBaseUrl,
    clientId: options.clientId,
    connectionId: createConnectionId(),
    enabled: options.sse?.enabled ?? true,
    getAccessToken: () => session.accessToken,
    path: options.sse?.path,
  });

  return {
    ...http,
    destroy: () => {
      http.setUnauthorizedHandler(null);
      sse.destroy();
    },
    session,
    sse,
  };
}
