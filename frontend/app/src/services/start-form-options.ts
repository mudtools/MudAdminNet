/**
 * 通用表单渲染器的选项加载层：字典、远程数据源与办理人（人员/部门）。
 *
 * - 字典与远程数据源按 key 做进程内缓存，同一张表单里多个字段共用一次请求；
 * - 办理人按关键字远程检索（不做全量缓存），已选标识用 feedback 端点补名称；
 * - 所有失败都向上抛出，由字段组件给出可见提示，不静默降级成空选项。
 */

import type { MobileApi } from '@/api/client';
import type { StartFormOption } from '@/services/start-form-schema';

const dictCache = new Map<string, Promise<StartFormOption[]>>();
const remoteCache = new Map<string, Promise<StartFormOption[]>>();
const handlerLabelCache = new Map<string, string>();

/** 字典选项：登录即可读，按字典类型缓存。 */
export function loadDictOptions(
  api: MobileApi,
  dictType: string,
): Promise<StartFormOption[]> {
  const cached = dictCache.get(dictType);
  if (cached) return cached;
  const request = api
    .formDictOptions(dictType)
    .then((rows) =>
      rows.map((row) => ({
        label: row.label || String(row.value),
        value: row.value,
      })),
    )
    .catch((reason) => {
      dictCache.delete(dictType);
      throw reason;
    });
  dictCache.set(dictType, request);
  return request;
}

/** 远程数据源选项：只持有登记键，真实地址与凭据全部留在服务端。 */
export function loadRemoteOptions(
  api: MobileApi,
  sourceKey: string,
): Promise<StartFormOption[]> {
  const cached = remoteCache.get(sourceKey);
  if (cached) return cached;
  const request = api
    .formRemoteOptions(sourceKey)
    .then((rows) =>
      rows.map((row) => ({
        label: row.label || String(row.value),
        value: row.value,
      })),
    )
    .catch((reason) => {
      remoteCache.delete(sourceKey);
      throw reason;
    });
  remoteCache.set(sourceKey, request);
  return request;
}

/** 办理人检索：仅允许「用户/部门」两种类型，避免规则被改成非法值后直接打到后端。 */
export async function searchHandlerOptions(
  api: MobileApi,
  handlerType: '用户' | '部门',
  keyword: string,
): Promise<StartFormOption[]> {
  const rows = await api.formHandlerOptions({
    handlerName: keyword.trim() || undefined,
    handlerType,
    pageNum: 1,
    pageSize: 20,
  });
  return rows.map((row) => {
    const value = row.storageId;
    const label = row.handlerName || row.handlerCode || value;
    handlerLabelCache.set(value, label);
    return { label, value };
  });
}

/** 已选标识不在当前结果页时回显名称。 */
export async function resolveHandlerLabels(
  api: MobileApi,
  storageIds: string[],
): Promise<Map<string, string>> {
  const missing = storageIds.filter((id) => id && !handlerLabelCache.has(id));
  if (missing.length > 0) {
    const rows = await api.formHandlerFeedback(missing);
    for (const row of rows) {
      handlerLabelCache.set(row.storageId, row.handlerName || row.storageId);
    }
  }
  const result = new Map<string, string>();
  for (const id of storageIds) {
    const label = handlerLabelCache.get(id);
    if (label) result.set(id, label);
  }
  return result;
}

/** 已缓存的办理人名称（避免重复请求）。 */
export function peekHandlerLabel(storageId: string): string | undefined {
  return handlerLabelCache.get(storageId);
}

/** 表单卸载/账号切换时清空缓存，避免跨流程、跨账号复用旧选项。 */
export function clearStartFormOptionCache(): void {
  dictCache.clear();
  remoteCache.clear();
  handlerLabelCache.clear();
}
