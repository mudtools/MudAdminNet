import type { ID, PageQuery } from '@/api/common';

import type {
  SysSensitiveTermRule,
  SysSensitiveTermRuleBo,
  SysSensitiveTermRuleQuery,
} from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  root = '/system/sensitive-term',
}

/**
 * 分页查询敏感词规则
 */
export function sensitiveTermList(
  params?: PageQuery & SysSensitiveTermRuleQuery,
) {
  return alovaInstance.get<SysSensitiveTermRule[]>(`${Api.root}/list`, {
    params,
  });
}

/**
 * 查询规则详情
 */
export function sensitiveTermInfo(ruleId: ID) {
  return alovaInstance.get<SysSensitiveTermRule>(`${Api.root}/${ruleId}`);
}

/**
 * 新增规则
 */
export function sensitiveTermAdd(data: SysSensitiveTermRuleBo) {
  return alovaInstance.postWithMsg<void>(Api.root, data);
}

/**
 * 修改规则（含启停切换，version 必传）
 */
export function sensitiveTermUpdate(data: SysSensitiveTermRuleBo) {
  return alovaInstance.putWithMsg<void>(Api.root, data);
}

/**
 * 脱敏效果预览：按当前生效规则替换文本，忽略豁免（模拟普通用户）
 */
export function sensitiveTermPreview(text: string) {
  return alovaInstance.post<string>(`${Api.root}/preview`, { text });
}
