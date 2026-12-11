import type { ID } from '@/api/common';

export interface Notice {
  noticeId: ID;
  noticeTitle: string;
  noticeType: string;
  noticeContent: string;
  status: string;
  remark: string;
  // 创建者是雪花用户主键，后端按字符串下发
  createBy: ID;
  createByName: string;
  createTime: string;
}
