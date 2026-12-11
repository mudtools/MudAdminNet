import type { ID } from '@/api/common';

export interface Notice {
  noticeId: ID;
  noticeTitle: string;
  noticeType: string;
  noticeContent: string;
  status: string;
  remark: string;
  createBy: number;
  createByName: string;
  createTime: string;
}
