import type { ID, PageQuery, PageResult } from '@/api/common';

import type {
  FlowFormDataDetailVo,
  FlowFormDataQueryBo,
  FlowFormDataStatisticsVo,
  FlowFormDataVo,
} from './model';

import { commonExport } from '@/api/helper';
import { alovaInstance } from '@/utils/http';

/**
 * 单据分页（按表单 + 数据权限，状态由实例派生）
 * @param formId 表单主键
 * @param params 查询条件 + 分页/排序
 */
export function flowFormDataList(
  formId: ID,
  params: FlowFormDataQueryBo & PageQuery,
) {
  return alovaInstance.get<PageResult<FlowFormDataVo>>(
    `/workflow/form/${formId}/data/list`,
    { params },
  );
}

/**
 * 单据详情（数据范围 + 实例参与人双重校验）
 * @param dataId 单据主键
 */
export function flowFormDataDetail(dataId: ID) {
  return alovaInstance.get<FlowFormDataDetailVo>(
    `/workflow/form/data/${dataId}`,
  );
}

/**
 * 单据统计（总数 + 状态分布，数据权限内）
 * @param params formId 为空时统计全部可见单据
 */
export function flowFormDataStatistics(params?: { formId?: ID }) {
  return alovaInstance.get<FlowFormDataStatisticsVo>(
    '/workflow/form/data/statistics',
    { params },
  );
}

/**
 * 单据导出（动态列；筛选条件走 query，formId 从 data 中取出走路径）
 * @param data 与列表查询同形状，必须含 formId
 */
export function flowFormDataExport(data: FlowFormDataQueryBo & { formId: ID }) {
  const { formId, ...params } = data;
  return commonExport(`/workflow/form/${formId}/data/export`, params);
}
