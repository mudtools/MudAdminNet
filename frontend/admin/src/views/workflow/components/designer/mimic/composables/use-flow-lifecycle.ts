import type { FlowDocument, WorkflowFieldDescriptor } from '@mud/workflow/core';

import type { ComputedRef, Ref } from 'vue';

import { onBeforeUnmount, onMounted, ref, watch } from 'vue';

import { flowFormFields } from '@/api/workflow/form';
import {
  clearStaleBusinessDescriptor,
  extractFormFields,
  parseStoredBusinessDescriptor,
} from '@mud/workflow/core';

import { parseDesignSchema } from './flow-form-schema-text';
import { writeDraft } from './use-flow-draft';

export interface FlowTrackingDeps {
  activeDraftKey: Ref<string>;
  dirty: ComputedRef<boolean>;
  disabled: ComputedRef<boolean>;
  document: Ref<FlowDocument>;
  draftReady: Ref<boolean>;
  notify: (message: string) => void;
  panelOpen: Ref<boolean>;
  previewOpen: Ref<boolean>;
  problemOpen: Ref<boolean>;
  snapshot: () => string;
  t: (key: string, args?: Record<string, unknown>) => string;
}

/**
 * 字段目录派生、草稿定时保存与离开确认。
 * 只读/监听文档与草稿，不发起定义加载（见 use-flow-definition）。
 */
export function useFlowLifecycle(deps: FlowTrackingDeps) {
  const {
    activeDraftKey,
    dirty,
    disabled,
    document,
    draftReady,
    panelOpen,
    previewOpen,
    problemOpen,
    snapshot,
    t,
  } = deps;

  const fieldDescriptors = ref<readonly WorkflowFieldDescriptor[] | undefined>(
    undefined,
  );
  const fieldCatalogError = ref('');
  const fieldCatalogLoading = ref(false);
  let fieldDescriptorsRequest = 0;

  watch(
    [
      () => document.value.formBinding,
      () => document.value.formDesign?.schema,
      () => document.value.startExt?.BusinessFormDescriptor,
    ],
    async () => {
      const request = ++fieldDescriptorsRequest;
      fieldDescriptors.value = undefined;
      fieldCatalogError.value = '';
      fieldCatalogLoading.value = false;
      const binding = document.value.formBinding;
      try {
        if (binding?.kind === 'ONLINE') {
          const design = document.value.formDesign;
          if (design?.schema) {
            fieldDescriptors.value = extractFormFields(
              parseDesignSchema(design.schema),
            );
            return;
          }
          if (!binding.formId) {
            fieldDescriptors.value = [];
            return;
          }
          if (!binding.formVersionId) {
            // 非 blocking：目录未就绪保持 undefined，由 onlineVersionWarning 提示补选精确版本。
            // 只有「就绪且为空」才是 []，避免把未就绪误判成空目录而报字段未声明。
            fieldDescriptors.value = undefined;
            return;
          }
          fieldCatalogLoading.value = true;
          const fields = await flowFormFields(
            binding.formId,
            binding.formVersionId,
          );
          if (request !== fieldDescriptorsRequest) return;
          fieldDescriptors.value = fields ?? [];
        } else if (binding?.kind === 'BUSINESS') {
          // 缺描述符或描述符非法都属「未就绪」：保持 undefined 让字段相关校验降级，
          // 由定义级校验给出软拦截/错误，不再把 formData.* 条件误报成「字段未声明」。
          const parsed = parseStoredBusinessDescriptor(
            document.value.startExt?.BusinessFormDescriptor,
            binding.route,
          );
          fieldDescriptors.value = parsed.descriptor?.fields;
        }
      } catch (error) {
        if (request !== fieldDescriptorsRequest) return;
        fieldCatalogError.value =
          error instanceof Error
            ? error.message
            : t('pages.workflow.mimic.designer.fieldCatalogLoadFailed');
      } finally {
        if (request === fieldDescriptorsRequest) {
          fieldCatalogLoading.value = false;
        }
      }
    },
    { immediate: true },
  );

  /**
   * 模式切换 / 撤销 / 草稿恢复后的残留清理：
   * formBinding 不再是 BUSINESS 而 startExt 仍带描述符时直接修正当前态；
   * 不产生历史记录，避免污染撤销栈。
   */
  watch(
    () => document.value.formBinding?.kind,
    (kind) => {
      if (kind === 'BUSINESS') return;
      clearStaleBusinessDescriptor(document.value);
    },
  );

  let draftTimer: ReturnType<typeof setTimeout> | undefined;
  // 最近一次保存成功时的文档快照：保存回写 revision 会再次触发草稿监听，
  // 内容与已保存一致时不再回写，避免下次进入页面把已保存内容误报为“未保存修改”。
  let persistedSnapshot: null | string = null;

  watch(
    document,
    () => {
      if (!draftReady.value || disabled.value || !activeDraftKey.value) return;
      if (draftTimer) clearTimeout(draftTimer);
      draftTimer = setTimeout(() => {
        const current = snapshot();
        if (persistedSnapshot !== null && current === persistedSnapshot) return;
        writeDraft(activeDraftKey.value, current);
      }, 1000);
    },
    { deep: true },
  );

  function markPersistedSnapshot(): void {
    persistedSnapshot = snapshot();
  }

  function handleKeydown(event: KeyboardEvent) {
    if (event.key !== 'Escape') return;
    if (panelOpen.value) {
      panelOpen.value = false;
      return;
    }
    if (problemOpen.value) {
      problemOpen.value = false;
      return;
    }
    if (previewOpen.value) previewOpen.value = false;
  }

  function handleBeforeUnload(event: BeforeUnloadEvent) {
    if (!dirty.value) return;
    event.preventDefault();
    event.returnValue = '';
  }

  onMounted(() => {
    window.addEventListener('keydown', handleKeydown);
    window.addEventListener('beforeunload', handleBeforeUnload);
  });

  onBeforeUnmount(() => {
    ++fieldDescriptorsRequest;
    window.removeEventListener('keydown', handleKeydown);
    window.removeEventListener('beforeunload', handleBeforeUnload);
    if (draftTimer) clearTimeout(draftTimer);
  });

  return {
    fieldCatalogError,
    fieldCatalogLoading,
    fieldDescriptors,
    markPersistedSnapshot,
  };
}
