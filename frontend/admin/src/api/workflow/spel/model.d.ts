import type { ID } from '@/api/common';

export interface Spel {
  id: ID;
  componentName: string;
  methodName: string;
  methodParams: string;
  viewSpel: string;
  status: string;
  remark: string;
  createTime: string;
}
