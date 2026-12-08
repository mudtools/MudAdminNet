/**
 * 通用表单渲染器的选项加载层：字典、远程数据源（办理人见 `handler-select-source.ts`）。
 *
 * - 字典与远程数据源按 key 做进程内缓存，同一张表单里多个字段共用一次请求；
 * - 所有失败都向上抛出，由字段组件给出可见提示，不静默降级成空选项。
 */

import type { MobileApi } from '@/api/client';
import type { StartFormOption } from '@/services/start-form-schema';

const dictCache = new Map<string, Promise<StartFormOption[]>>();
const remoteCache = new Map<string, Promise<StartFormOption[]>>();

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

/** 表单卸载/账号切换时清空缓存，避免跨流程、跨账号复用旧选项。 */
export function clearStartFormOptionCache(): void {
  dictCache.clear();
  remoteCache.clear();
}
