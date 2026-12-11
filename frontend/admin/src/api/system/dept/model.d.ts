import type { ID } from '@/api/common';

export interface Dept {
  createBy: string;
  createTime: string;
  updateBy?: string;
  updateTime?: string;
  remark?: string;
  deptId: number;
  parentId: ID;
  ancestors: string;
  deptName: string;
  orderNum: number;
  leader: string;
  phone: string;
  email: string;
  status: string;
  delFlag: string;
  parentName?: string;
  children?: Dept[];
  /** 乐观锁版本号（编辑提交回传做强 CAS） */
  version?: number;
}
