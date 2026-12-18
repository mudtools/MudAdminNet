import type { ID } from '@/api/common';

export interface DictType {
  createTime: string;
  /** 字典数据条数（列表与详情返回，下拉选项不返回） */
  dataCount?: number;
  dictId: ID;
  dictName: string;
  dictType: string;
  remark: string;
  status: string;
}
