import type { AlovaInstanceType } from '@mud/contracts/http';

import { runtime } from '@/runtime';

export type { AlovaInstanceType };

export const alovaInstance: AlovaInstanceType = runtime.http;
