import type { ID } from '@/api/common';

export interface DictType {
  createTime: string;
  dictId: ID;
  dictName: string;
  dictType: string;
  remark: string;
  status: string;
}
