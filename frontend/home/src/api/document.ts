import { createDocumentApi } from '@mud/documents/api';

import { runtime } from '@/runtime';

/** 业务端文档 API：与三端共享同一套 URL/类型，只注入业务端 runtime。 */
export const documentApi = createDocumentApi(runtime.http);
