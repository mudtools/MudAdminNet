import type { ID, PageQuery } from '@/api/common';

import type {
  SysSensitiveTermRule,
  SysSensitiveTermRuleBo,
  SysSensitiveTermRuleQuery,
} from './model';

import { runtime } from '@/runtime';

enum Api {
  root = '/system/sensitive-term',
}

/**
 * 分页查询敏感词规则
 */
export function sensitiveTermList(
  params?: PageQuery & SysSensitiveTermRuleQuery,
) {
  return runtime.http.get<SysSensitiveTermRule[]>(`${Api.root}/list`, {
    params,
  });
}

/**
 * 查询规则详情
 */
export function sensitiveTermInfo(ruleId: ID) {
  return runtime.http.get<SysSensitiveTermRule>(`${Api.root}/${ruleId}`);
}

/**
 * 新增规则
 */
export function sensitiveTermAdd(data: SysSensitiveTermRuleBo) {
  return runtime.http.postWithMsg<void>(Api.root, data);
}

/**
 * 修改规则（含启停切换，version 必传）
 */
export function sensitiveTermUpdate(data: SysSensitiveTermRuleBo) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

/**
 * 脱敏效果预览：按当前生效规则替换文本，忽略豁免（模拟普通用户）
 */
export function sensitiveTermPreview(text: string) {
  return runtime.http.post<string>(`${Api.root}/preview`, { text });
}
