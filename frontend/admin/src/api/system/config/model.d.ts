import type { ID } from '@/api/common';

export interface SysConfig {
  configId: ID;
  configName: string;
  configKey: string;
  configValue: string;
  configType: string;
  remark: string;
  createTime: string;
}
