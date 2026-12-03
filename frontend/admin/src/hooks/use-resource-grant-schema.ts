import type { ResourceAccessSchema } from '@/api/security/resource-grant';

import { ref } from 'vue';

import { getResourceAccessSchema } from '@/api/security/resource-grant';

/**
 * 拉取资源访问描述符并缓存（描述符由后端描述符目录下发，进程内静态不变）。
 * 多个弹窗共用同一资源类型时只发一次请求。
 */
const schemaCache = new Map<string, Promise<ResourceAccessSchema>>();

export function useResourceGrantSchema(resourceType: string) {
  const schema = ref<null | ResourceAccessSchema>(null);
  const loading = ref(false);
  const error = ref('');

  async function load() {
    loading.value = true;
    error.value = '';
    try {
      let pending = schemaCache.get(resourceType);
      if (!pending) {
        pending = getResourceAccessSchema(resourceType);
        schemaCache.set(resourceType, pending);
        pending.catch(() => schemaCache.delete(resourceType));
      }
      schema.value = await pending;
    } catch (caught) {
      schemaCache.delete(resourceType);
      error.value =
        caught instanceof Error ? caught.message : '资源授权描述符加载失败';
    } finally {
      loading.value = false;
    }
  }

  return { error, load, loading, schema };
}
