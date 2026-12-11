/**
 * @description: 单据规则接口模型
 */

import type { ID } from '@/api/common';

/** 模板分段（各 kind 只使用自己的字段） */
export interface BillCodeSegment {
  /** 分段类型：literal/date/field/serial/random/uuid */
  kind: string;
  /** literal：原样文本 */
  value?: string;
  /** date：日期格式 */
  format?: string;
  /** field：变量名（表单顶层标量字段） */
  variable?: string;
  /** field：变量最大长度 */
  maxLength?: number;
  /** field：大小写（keep/upper/lower） */
  case?: string;
  /** serial：流水位数 */
  width?: number;
  /** serial：起始值 */
  start?: number;
  /** serial：步长 */
  step?: number;
  /** serial：重置周期（none/daily/monthly/yearly） */
  reset?: string;
  /** random：长度 */
  length?: number;
  /** random：字符集（numeric/alnum） */
  charset?: string;
}

/** 单据规则 */
export interface SysBillRule {
  id?: ID;
  ruleCode?: string;
  ruleName?: string;
  /** 分类（字典 bill_rule_category） */
  category?: string;
  segments?: BillCodeSegment[];
  /** 是否要求唯一（Y/N） */
  uniqueFlag?: string;
  /** IANA 时区 */
  timeZone?: string;
  /** 状态（0 正常 / 1 停用） */
  status?: string;
  sort?: number;
  remark?: string;
  /** 示例值（服务端试算，[变量] 占位） */
  example?: string;
  createTime?: string;
  updateTime?: string;
  /** 乐观锁版本号（修改必须回传） */
  version?: number;
  keyword?: string;
}

/** 规则选择器条目 */
export interface SysBillRuleOption {
  id: ID;
  ruleCode?: string;
  ruleName?: string;
  category?: string;
  example?: string;
  status?: string;
}

/** 规则计数器 */
export interface SysBillRuleSequence {
  ruleId: ID;
  ruleCode?: string;
  ruleName?: string;
  serialWidth: number;
  start: number;
  step: number;
  currentValue: number;
  currentPeriod?: string;
  maxSerial: number;
  lastIssuedTime?: string;
}

/** 试算结果 */
export interface BillCodePreview {
  code?: string;
  ruleCode?: string;
  period?: string;
  serial?: null | number;
  missingVariables: string[];
}
