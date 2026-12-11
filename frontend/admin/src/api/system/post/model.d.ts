import type { ID } from '@/api/common';

/**
 * @description: Post interface
 */
export interface Post {
  postId: ID;
  postCode: string;
  postName: string;
  postSort: number;
  status: string;
  remark: string;
  createTime: string;
  /** 乐观锁版本号（编辑提交回传做强 CAS） */
  version?: number;
}
