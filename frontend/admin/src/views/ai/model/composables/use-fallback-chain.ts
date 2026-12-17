import type { ComputedRef } from 'vue';

import type { ModelDrawerFormData } from './model-form-rules';
import type { ModelOption } from './use-model-options';

import { computed, ref } from 'vue';

import { aiModelList } from '@/api/ai/model';

import { MAX_FALLBACK_CHAIN } from '../model';

/** 降级链槽位：候选与写回逻辑从表单组合式函数中拆出，保持单文件预算 */
export function useFallbackChain(form: ModelDrawerFormData) {
  /** 降级模型候选：其它「已启用」的 Chat 模型（后端也会校验存在且启用） */
  const fallbackOptions = ref<ModelOption[]>([]);

  /**
   * 降级链槽位视图：数组顺序即降级顺序（第 1 槽最先重试）。
   * 槽位式多选天然有序、无重复，避免多选框按候选顺序重排导致顺序丢失。
   */
  const fallbackSlots: ComputedRef<(null | string)[]> = computed(() => {
    const chain = form.fallbackChain ?? [];
    return Array.from(
      { length: MAX_FALLBACK_CHAIN },
      (_, index): null | string => chain[index] ?? null,
    );
  });

  /** 各槽位候选：排除当前模型自身与其它槽已选值，防止重复进入降级链 */
  const fallbackSlotOptions = computed<ModelOption[][]>(() =>
    fallbackSlots.value.map((_, slot) =>
      fallbackOptions.value.filter(
        (item) =>
          item.value !== form.modelKey &&
          !fallbackSlots.value.some(
            (selected, index) => index !== slot && selected === item.value,
          ),
      ),
    ),
  );

  /** 写回某一顺位：清空中间槽时后续槽整体前移，保持数组紧凑有序 */
  function setFallbackSlot(slot: number, value?: null | string) {
    const next = fallbackSlots.value.map((selected, index) =>
      index === slot ? (value ?? null) : selected,
    );
    form.fallbackChain = next.filter((item): item is string => !!item);
  }

  async function loadFallbackOptions(selfKey?: string) {
    try {
      const page = await aiModelList({ pageNum: 1, pageSize: 200 });
      fallbackOptions.value = (page?.rows ?? [])
        .filter(
          (item) =>
            item.status === '0' &&
            (item.modelType ?? 'Chat') === 'Chat' &&
            item.modelKey !== selfKey &&
            item.modelKey !== form.modelKey,
        )
        .map((item) => ({
          label: `${item.displayName}（${item.modelKey}）`,
          value: item.modelKey,
        }));
    } catch {
      // 候选拉取失败不阻断表单：手填由后端校验兜底
      fallbackOptions.value = [];
    }
  }

  return {
    fallbackOptions,
    fallbackSlotOptions,
    fallbackSlots,
    loadFallbackOptions,
    setFallbackSlot,
  };
}
