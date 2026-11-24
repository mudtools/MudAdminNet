import type { ID, IDS, PageResult } from '@/api/common';

import type { DemoForm, DemoQuery, DemoVO } from './model';

import { commonExport } from '@/api/helper';
import { alovaInstance } from '@/utils/http';

/**
 * 查询测试单表列表
 * @param params
 * @returns 测试单表列表
 */
export function demoList(params?: DemoQuery) {
  return alovaInstance.get<PageResult<DemoVO>>('/demo/testDemo/list', {
    params,
  });
}

/**
 * 导出 Excel（筛选条件走 query，与列表同形状）
 * @param data 查询参数
 * @returns blob
 */
export function demoExport(data: Record<string, any>) {
  return commonExport('/demo/testDemo/export', data);
}

/**
 * 导出 PDF（与 Excel 共用列映射与查询）
 * @param data 查询参数
 * @returns blob
 */
export function demoExportPdf(data: Record<string, any>) {
  return commonExport('/demo/testDemo/exportPdf', data);
}

/**
 * 查询测试单表详情
 * @param id id
 * @returns 测试单表详情
 */
export function demoInfo(id: ID) {
  return alovaInstance.get<DemoVO>(`/demo/testDemo/${id}`);
}

/**
 * 新增测试单表
 * @param data
 * @returns void
 */
export function demoAdd(data: DemoForm) {
  return alovaInstance.postWithMsg<void>('/demo/testDemo', data);
}

/**
 * 更新测试单表
 * @param data
 * @returns void
 */
export function demoUpdate(data: DemoForm) {
  return alovaInstance.putWithMsg<void>('/demo/testDemo', data);
}

/**
 * 删除测试单表
 * @param id id
 * @returns void
 */
export function demoRemove(id: ID | IDS) {
  return alovaInstance.deleteWithMsg<void>(`/demo/testDemo/${id}`);
}
