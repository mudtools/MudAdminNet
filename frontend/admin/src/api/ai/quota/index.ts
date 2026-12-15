import type { ID, IDS, PageResult } from '@/api/common';
import type {
  AiQuotaAssignmentBatchBo,
  AiQuotaAssignmentBo,
  AiQuotaAssignmentUpdateBo,
  AiQuotaAssignmentVo,
  AiQuotaBatchResultVo,
  AiQuotaEffectiveVo,
  AiQuotaPolicyBo,
  AiQuotaPolicyOptionVo,
  AiQuotaPolicyQueryFilter,
  AiQuotaPolicyVo,
  AiQuotaQueryFilter,
} from '@mud/contracts/ai';

import { runtime } from '@/runtime';

enum Api {
  batch = '/ai/quota/batch',
  effective = '/ai/quota/effective',
  page = '/ai/quota/page',
  policyOptions = '/ai/quota/policy/options',
  policyPage = '/ai/quota/policy/page',
  policyRoot = '/ai/quota/policy',
  root = '/ai/quota',
}

/** 额度绑定分页（主体 / 策略 / 模型 / 关键字筛选） */
export function aiQuotaPage(params: AiQuotaQueryFilter) {
  return runtime.http.get<PageResult<AiQuotaAssignmentVo>>(Api.page, {
    params,
  });
}

/** 额度绑定详情 */
export function aiQuotaInfo(id: ID) {
  return runtime.http.get<AiQuotaAssignmentVo>(`${Api.root}/${id}`);
}

/** 新增额度绑定（同主体同模型唯一，重复由后端拒绝并提示） */
export function aiQuotaAdd(data: AiQuotaAssignmentBo) {
  return runtime.http.postWithMsg<void>(Api.root, data);
}

/** 批量绑定（返回新增 / 跳过 / 覆盖三类计数） */
export function aiQuotaBatch(data: AiQuotaAssignmentBatchBo) {
  return runtime.http.post<AiQuotaBatchResultVo>(Api.batch, data);
}

/** 修改额度绑定（只允许换策略） */
export function aiQuotaUpdate(data: AiQuotaAssignmentUpdateBo) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

/** 批量解绑（逗号分隔主键） */
export function aiQuotaRemove(ids: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${ids}`);
}

/** 额度策略分页（含被引用数量） */
export function aiQuotaPolicyPage(params: AiQuotaPolicyQueryFilter) {
  return runtime.http.get<PageResult<AiQuotaPolicyVo>>(Api.policyPage, {
    params,
  });
}

/** 额度策略下拉（绑定表单用） */
export function aiQuotaPolicyOptions() {
  return runtime.http.get<AiQuotaPolicyOptionVo[]>(Api.policyOptions);
}

/** 额度策略详情 */
export function aiQuotaPolicyInfo(id: ID) {
  return runtime.http.get<AiQuotaPolicyVo>(`${Api.policyRoot}/${id}`);
}

/** 新增额度策略 */
export function aiQuotaPolicyAdd(data: AiQuotaPolicyBo) {
  return runtime.http.postWithMsg<void>(Api.policyRoot, data);
}

/** 修改额度策略（改值对全部引用绑定生效） */
export function aiQuotaPolicyUpdate(data: AiQuotaPolicyBo) {
  return runtime.http.putWithMsg<void>(Api.policyRoot, data);
}

/** 删除额度策略（被引用时后端拒绝并提示引用数） */
export function aiQuotaPolicyRemove(ids: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.policyRoot}/${ids}`);
}

/** 额度试算：指定用户 + 模型的生效额度与来源链路 */
export function aiQuotaEffective(userId: ID, modelKey: string) {
  return runtime.http.get<AiQuotaEffectiveVo>(Api.effective, {
    params: { modelKey, userId },
  });
}
