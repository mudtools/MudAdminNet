import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type {
  BillCodePreview,
  SysBillRule,
  SysBillRuleOption,
  SysBillRuleSequence,
} from './model';

import { commonExport } from '@/api/helper';
import { alovaInstance } from '@/utils/http';

enum Api {
  billRuleExport = '/system/billRule/export',
  billRuleExportPdf = '/system/billRule/exportPdf',
  billRuleList = '/system/billRule/list',
  billRuleOptions = '/system/billRule/options',
  billRulePreview = '/system/billRule/preview',
  billRuleResetSequence = '/system/billRule/resetSequence',
  billRuleSequence = '/system/billRule/sequence',
  billRuleStatus = '/system/billRule/changeStatus',
  root = '/system/billRule',
}

/**
 * 分页查询单据规则
 * @param params 查询参数
 */
export function billRuleList(params?: PageQuery) {
  return alovaInstance.get<PageResult<SysBillRule>>(Api.billRuleList, {
    params,
  });
}

/**
 * 查询单据规则详情
 * @param id 规则 id
 */
export function billRuleInfo(id: ID) {
  return alovaInstance.get<SysBillRule>(`${Api.root}/${id}`);
}

/**
 * 规则选择器（在线表单 billCode 控件使用，仅返回可用规则）
 */
export function billRuleOptions() {
  return alovaInstance.get<SysBillRuleOption[]>(Api.billRuleOptions);
}

/**
 * 查询规则计数器
 * @param id 规则 id
 */
export function billRuleSequence(id: ID) {
  return alovaInstance.get<SysBillRuleSequence | null>(
    `${Api.root}/${id}/sequence`,
  );
}

/**
 * 试算单号（不消耗流水；缺失字段以 [变量] 占位）
 * @param data 规则编码与字段示例值
 */
export function billRulePreview(data: {
  ruleCode?: string;
  variables?: Record<string, null | string>;
}) {
  return alovaInstance.post<BillCodePreview>(Api.billRulePreview, data);
}

/**
 * 新增单据规则
 * @param data 参数
 */
export function billRuleAdd(data: Partial<SysBillRule>) {
  return alovaInstance.postWithMsg<void>(Api.root, data);
}

/**
 * 修改单据规则
 * @param data 参数（必须回传 version）
 */
export function billRuleUpdate(data: Partial<SysBillRule>) {
  return alovaInstance.putWithMsg<void>(Api.root, data);
}

/**
 * 启停单据规则
 * @param id 规则 id
 * @param status 0 正常 / 1 停用
 * @param version 乐观锁版本号（列表行回传）
 */
export function billRuleChangeStatus(id: ID, status: string, version?: number) {
  return alovaInstance.putWithMsg<void>(Api.billRuleStatus, undefined, {
    params: { id, status, version },
  });
}

/**
 * 删除单据规则
 * @param ids 规则 id 串
 */
export function billRuleRemove(ids: IDS) {
  return alovaInstance.deleteWithMsg<void>(`${Api.root}/${ids}`);
}

/**
 * 重置流水（原因必填；已发出过的单号可能重复）
 * @param data 规则 id 与原因
 */
export function billRuleResetSequence(data: { id: ID; reason: string }) {
  return alovaInstance.putWithMsg<void>(Api.billRuleResetSequence, data);
}

/**
 * 导出单据规则
 * @param params 查询参数（与列表同形状）
 */
export function billRuleExport(params: Record<string, any> = {}) {
  return commonExport(Api.billRuleExport, params);
}

/**
 * 导出单据规则 PDF
 * @param params 筛选条件
 * @returns blob
 */
export function billRuleExportPdf(params: Record<string, any> = {}) {
  return commonExport(Api.billRuleExportPdf, params);
}
