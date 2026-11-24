import type { ID } from '@/api/common';

/**
 * @description: 业务敏感词规则
 */
export interface SysSensitiveTermRule {
  ruleId: ID;
  /** 真实敏感词 */
  term: string;
  /** 展示别名（须含非字母数字符号，如 #TXGC#） */
  alias: string;
  enabled: boolean;
  /** 生效起点（UTC ISO 8601，含） */
  effectiveFrom?: null | string;
  /** 生效终点（UTC ISO 8601，不含） */
  effectiveTo?: null | string;
  /** 豁免角色标识（逗号分隔） */
  exemptRoleKeys?: null | string;
  /** 豁免权限标识（逗号分隔） */
  exemptPerms?: null | string;
  remark?: null | string;
  createTime?: null | string;
  updateTime?: null | string;
  /** 乐观锁版本号（编辑提交回传做强 CAS） */
  version?: null | number;
}

/** 新增/修改入参 */
export interface SysSensitiveTermRuleBo {
  ruleId?: ID | null;
  term: string;
  alias: string;
  enabled: boolean;
  effectiveFrom?: null | string;
  effectiveTo?: null | string;
  exemptRoleKeys?: null | string;
  exemptPerms?: null | string;
  remark?: null | string;
  version?: null | number;
}

/** 查询条件 */
export interface SysSensitiveTermRuleQuery {
  term?: string;
  alias?: string;
  enabled?: boolean | string;
  keyword?: string;
}
