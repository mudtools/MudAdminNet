import type {
  ChildNodeVo,
  HandlerAuthVo,
  ListenerVo,
} from '@/api/workflow/designer/model';
import type { FieldPermissionRow, ListenerRow } from '@mud/workflow/core';

import type { FlowEditorContext } from './use-flow-editor';

import {
  computed,
  nextTick,
  onBeforeUnmount,
  onMounted,
  ref,
  watch,
} from 'vue';

import {
  handlerFeedback,
  listenerList,
  nodeExt,
} from '@/api/workflow/designer';
import { useVbenModal } from '@/components';
import { useI18n } from '@mud/ui/locales';
import {
  buildFieldPermissionMap,
  FIELD_PERMISSION_EXT_CODE,
  formatNodeEventLabel,
  isKnownPermissionCode,
  joinListenerPath,
  joinListenerType,
  parseFieldPermissions,
  parseListenerRows,
} from '@mud/workflow/core';
import { Modal } from 'antdv-next';

import HandlerSelectModal from '../../handler/handler-select-modal.vue';
import { useApprovalCode } from './use-approval-code';
import {
  omitFieldPermission,
  useApprovalExtension,
} from './use-approval-extension';
import { useApprovalStep } from './use-approval-step';
import { findApprovalStep } from './use-flow-editor';

/**
 * 审批节点面板的全部状态与行为：基础字段/编码/扩展属性分组合成，
 * 这里负责装配、办理人选择、同步与整体校验。
 */
export function useApprovalNode(editor: FlowEditorContext) {
  const { t } = useI18n() as unknown as {
    t: (key: string, args?: Record<string, unknown>) => string;
  };

  const api = useApprovalStep(editor);
  const code = useApprovalCode(editor);
  const extension = useApprovalExtension(editor);
  const { ext } = extension;

  const activeTab = ref('approver');

  const listeners = ref<ListenerVo[]>([]);
  const rows = ref<ListenerRow[]>([]);
  const extList = ref<ChildNodeVo[]>([]);
  const fieldPermissions = ref<FieldPermissionRow[]>([]);
  /** 高级页签注册扩展属性自检回调，校验时统一调度 */
  const extValidator = { fn: null as (() => Promise<boolean>) | null };

  const [SelectModal, selectModalApi] = useVbenModal({
    connectedComponent: HandlerSelectModal,
  });

  const knownExtList = computed(() =>
    extList.value.filter(
      (item) => item.code && isKnownPermissionCode(item.code),
    ),
  );
  const unknownExtList = computed(() =>
    extList.value.filter(
      (item) =>
        item.code !== FIELD_PERMISSION_EXT_CODE &&
        item.code !== 'AllowSelfApprove' &&
        (!item.code || !isKnownPermissionCode(item.code)),
    ),
  );

  function openSelect(tab?: string) {
    if (editor.openHandlerPicker) {
      editor.openHandlerPicker(api.stepId.value, tab);
      return;
    }
    selectModalApi.setData({
      selected: api.flags.value.map((flag) => ({
        handlerName: editor.nameMap.value[flag] ?? flag,
        storageId: flag,
      })),
      tab,
    });
    selectModalApi.open();
  }

  function handleUserSelect(selected: HandlerAuthVo[]) {
    const values = [
      ...new Set(
        selected
          .map((row) => row.storageId)
          .filter((value): value is string => Boolean(value)),
      ),
    ];
    editor.commit((draft) => {
      const target = findApprovalStep(draft.steps, api.stepId.value);
      if (target) target.permissionFlag = values;
    });
  }

  function handleRemove() {
    const current = api.step.value;
    if (!current) return;
    Modal.confirm({
      title: t('pages.workflow.mimic.approvalPanel.deleteTitle'),
      content: t('pages.workflow.mimic.approvalPanel.deleteContent', {
        name:
          current.name || t('pages.workflow.mimic.approvalPanel.unnamedNode'),
      }),
      okText: t('pages.common.delete'),
      okType: 'danger',
      cancelText: t('pages.common.cancel'),
      onOk: () => editor.remove(current.id),
    });
  }

  /** 节点事件只读提示：保存不丢配置 */
  const nodeEventLabel = computed(() =>
    formatNodeEventLabel(api.step.value?.event),
  );

  let initialized = false;
  let syncSeq = 0;

  watch(
    rows,
    (value) => {
      if (!initialized) return;
      const id = api.stepId.value;
      editor.commit(
        (draft) => {
          const target = findApprovalStep(draft.steps, id);
          if (!target) return;
          target.listenerType = joinListenerType(value) || undefined;
          target.listenerPath = joinListenerPath(value) || undefined;
        },
        { historyKey: `approval.listener.${id}` },
      );
    },
    { deep: true },
  );

  watch(
    ext,
    (value) => {
      if (!initialized) return;
      const id = api.stepId.value;
      editor.commit(
        (draft) => {
          const target = findApprovalStep(draft.steps, id);
          if (!target) return;
          const next = { ...value };
          // 字段权限由独立编辑器维护，这里保留文档中的最新值，避免被扩展属性保存覆盖
          const fieldPermission = target.ext?.[FIELD_PERMISSION_EXT_CODE];
          if (fieldPermission === undefined) {
            target.ext = omitFieldPermission(next);
          } else {
            next[FIELD_PERMISSION_EXT_CODE] = fieldPermission;
            target.ext = next;
          }
        },
        { historyKey: `approval.ext.${id}` },
      );
    },
    { deep: true },
  );

  watch(
    fieldPermissions,
    (rows) => {
      if (!initialized) return;
      const id = api.stepId.value;
      const map = buildFieldPermissionMap(rows);
      editor.commit(
        (draft) => {
          const target = findApprovalStep(draft.steps, id);
          if (!target) return;
          const next = { ...(target.ext ?? {}) };
          if (Object.keys(map).length === 0) {
            target.ext = omitFieldPermission(next);
          } else {
            next[FIELD_PERMISSION_EXT_CODE] = JSON.stringify(map);
            target.ext = next;
          }
        },
        { historyKey: `approval.fieldPermission.${id}` },
      );
    },
    { deep: true },
  );

  async function syncStep(resetTab = false) {
    const current = api.step.value;
    const seq = ++syncSeq;
    if (!current) return;
    initialized = false;
    if (resetTab) activeTab.value = 'approver';
    code.codeDraft.value = current.id;
    rows.value = parseListenerRows(current.listenerType, current.listenerPath);
    if (rows.value.length === 0) rows.value = [{}];
    extension.resetExt(current.ext ?? {}, extList.value);
    fieldPermissions.value = parseFieldPermissions(
      current.ext?.[FIELD_PERMISSION_EXT_CODE],
    );

    // 已选办理人名称回显（父级 nameMap 可能尚未刷新）
    const selected = current.permissionFlag.filter(Boolean);
    if (selected.length > 0) {
      try {
        const feedback = await handlerFeedback(selected);
        if (seq !== syncSeq) return;
        editor.nameMap.value = {
          ...editor.nameMap.value,
          ...Object.fromEntries(
            feedback.flatMap((item) =>
              item.handlerName
                ? ([[item.storageId, item.handlerName]] as const)
                : [],
            ),
          ),
        };
      } catch {
        // 回显失败不影响编辑
      }
    }
    await nextTick();
    if (seq !== syncSeq) return;
    initialized = true;
  }

  watch(api.stepId, () => {
    void syncStep(true);
  });

  onBeforeUnmount(() => {
    syncSeq++;
  });

  onMounted(async () => {
    try {
      listeners.value = await listenerList();
    } catch {
      listeners.value = [];
    }
    try {
      const tabs = await nodeExt();
      extList.value = (tabs ?? []).flatMap((tab) => tab.childs ?? []);
    } catch {
      extList.value = [];
    }
    await syncStep(true);
  });

  async function validate(): Promise<boolean> {
    if (extension.timeoutActionError.value) return false;
    return (await extValidator.fn?.()) ?? true;
  }

  return {
    ...api,
    ...code,
    ...extension,
    activeTab,
    codeDraft: code.codeDraft,
    extValidator,
    fieldPermissions,
    handleCodeBlur: () => code.handleCodeBlur(api.stepId.value),
    handleRemove,
    handleUserSelect,
    knownExtList,
    listeners,
    nodeEventLabel,
    openSelect,
    rows,
    SelectModal,
    syncStep,
    unknownExtList,
    validate,
  };
}
