import type { ID, IDS, PageQuery } from '@/api/common';

import type { DictData } from './dict-data-model';

import { commonExport } from '@/api/helper';
import { runtime } from '@/runtime';
import { UnauthorizedException } from '@mud/contracts/http';

enum Api {
  dictDataExport = '/system/dict/data/export',
  dictDataList = '/system/dict/data/list',
  root = '/system/dict/data',
  types = '/system/dict/data/types',
}

/**
 * 主要是DictTag组件使用
 * @param dictType 字典类型
 * @returns 字典数据
 */
export function dictDataInfo(dictType: string) {
  return runtime.http.get<DictData[]>(`${Api.root}/type/${dictType}`);
}

/**
 * 批量字典数据（页面一次拉取多个字典，减少并发请求）
 * @param dictTypes 字典类型列表
 * @returns 按类型分组的字典数据
 */
export function dictDataInfoBatch(dictTypes: string[]) {
  return runtime.http.get<Record<string, DictData[]>>(Api.types, {
    params: { dictTypes: dictTypes.join(',') },
  });
}

/**
 * 字典全局版本号（在线端轻量校验用）。
 * 未登录返回 null，让轮询直接跳过本轮，不产生无意义的 401。
 */
export async function dictDataVersion() {
  try {
    const version = await runtime.http.get<string>(`${Api.root}/version`);
    const parsed = Number(version);
    return Number.isFinite(parsed) ? parsed : null;
  } catch (error) {
    if (error instanceof UnauthorizedException) {
      return null;
    }
    throw error;
  }
}

/**
 * 字典数据
 * @param params 查询参数
 * @returns 字典数据列表
 */
export function dictDataList(params?: PageQuery) {
  return runtime.http.get<DictData[]>(Api.dictDataList, { params });
}

/**
 * 导出字典数据
 * @param data 表单参数
 * @returns blob
 */
export function dictDataExport(data: Partial<DictData>) {
  return commonExport(Api.dictDataExport, data);
}

/**
 * 删除
 * @param dictIds 字典ID Array
 * @returns void
 */
export function dictDataRemove(dictIds: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${dictIds}`);
}

/**
 * 新增
 * @param data 表单参数
 * @returns void
 */
export function dictDataAdd(data: Partial<DictData>) {
  return runtime.http.postWithMsg<void>(Api.root, data);
}

/**
 * 修改
 * @param data 表单参数
 * @returns void
 */
export function dictDataUpdate(data: Partial<DictData>) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

/**
 * 查询字典数据详细
 * @param dictCode 字典编码
 * @returns 字典数据
 */
export function dictDetailInfo(dictCode: ID) {
  return runtime.http.get<DictData>(`${Api.root}/${dictCode}`);
}
