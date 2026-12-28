import type { AiToolOptionItem } from '@/api/ai/tool/model';

import { computed, shallowRef } from 'vue';

import { getAiToolOptions } from '@/api/ai/tool';

const cachedTools = shallowRef<AiToolOptionItem[] | null>(null);
const loading = shallowRef(false);
const loadFailed = shallowRef(false);
let inflight: null | Promise<void> = null;

function loadToolOptions(force = false): Promise<void> {
  if (!force && cachedTools.value !== null) {
    return Promise.resolve();
  }
  if (inflight) {
    return inflight;
  }
  loading.value = true;
  loadFailed.value = false;
  inflight = getAiToolOptions()
    .then((result) => {
      cachedTools.value = result?.items ?? [];
      loadFailed.value = false;
    })
    .catch(() => {
      // 失败保留旧缓存并置错误态，由选择器展示重试入口而不中断面板
      loadFailed.value = true;
      if (cachedTools.value === null) {
        cachedTools.value = [];
      }
    })
    .finally(() => {
      loading.value = false;
      inflight = null;
    });
  return inflight;
}

/** 单测隔离用：清空模块级缓存与在途 Promise */
export function resetToolOptionsCache() {
  cachedTools.value = null;
  loading.value = false;
  loadFailed.value = false;
  inflight = null;
}

export function useToolOptions() {
  void loadToolOptions();

  return {
    tools: computed(() => cachedTools.value ?? []),
    loading,
    loadFailed,
    optionsReady: computed(() => cachedTools.value !== null),
    reload: () => loadToolOptions(true),
  };
}
