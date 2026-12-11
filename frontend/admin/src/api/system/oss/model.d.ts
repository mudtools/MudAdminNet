import type { ID } from '@/api/common';

export interface OssFile {
  ossId: string;
  fileName: string;
  originalName: string;
  fileSuffix: string;
  url: string;
  createTime: string;
  // 创建者是雪花用户主键，后端按字符串下发
  createBy: ID;
  createByName: string;
  service: string;
}

export interface OssConfig {
  ossConfigId: number;
  configKey: string;
  accessKey: string;
  secretKey: string;
  bucketName: string;
  prefix: string;
  endpoint: string;
  domain: string;
  isHttps: string;
  region: string;
  status: string;
  ext1: string;
  remark: string;
  accessPolicy: string;
}
