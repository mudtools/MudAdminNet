import type { ChildNodeVo } from '@/api/workflow/designer/model';

import type { FlowEditorContext } from './use-flow-editor';

import { computed, ref } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { FIELD_PERMISSION_EXT_CODE, initExtDefaults } from '@mud/workflow/core';
import { Modal } from 'antdv-next';

/**
 * 审批节点扩展属性：超时审批（时长/动作/提醒/转办）与发起人自审。
 * 该对象直接落在 node.ext，随 ext 深度监听统一回写文档。
 */
/** 生成不含字段权限键的扩展副本（字段权限由独立编辑器维护） */
export function omitFieldPermission(ext: Record<string, unknown>) {
  return Object.fromEntries(
    Object.entries(ext).filter(([key]) => key !== FIELD_PERMISSION_EXT_CODE),
  );
}

export function useApprovalExtension(editor: FlowEditorContext) {
  const { t } = useI18n() as unknown as {
    t: (key: string, args?: Record<string, unknown>) => string;
  };

  const ext = ref<Record<string, any>>({});
  let lastTimeout = '';

  const isTimeoutApproval = computed(() => Boolean(ext.value.timeout));
  const timeoutAction = computed<'autoPass' | 'suspend' | 'transferTo' | null>(
    () => {
      const raw = ext.value.timeoutAction;
      const text = String(
        (Array.isArray(raw) ? raw[0] : raw) ?? 'autoPass',
      ).trim();
      if (text === 'suspend') return 'suspend';
      if (text.startsWith('transferTo:')) return 'transferTo';
      if (text === 'autoPass') return 'autoPass';
      return null;
    },
  );
  const timeoutActionError = computed(() => {
    if (!ext.value.timeout) return '';
    const raw = ext.value.timeoutAction;
    const text = String(
      (Array.isArray(raw) ? raw[0] : raw) ?? 'autoPass',
    ).trim();
    if (text.startsWith('transferTo:')) {
      return text.slice('transferTo:'.length).trim()
        ? ''
        : t('pages.workflow.mimic.approvalPanel.timeoutTransferUnset');
    }
    return timeoutAction.value
      ? ''
      : t('pages.workflow.mimic.approvalPanel.timeoutActionInvalid');
  });
  const timeoutTransferTo = computed({
    get: () => {
      const raw = ext.value.timeoutAction;
      const text = String((Array.isArray(raw) ? raw[0] : raw) ?? '');
      return text.startsWith('transferTo:')
        ? text.slice('transferTo:'.length)
        : '';
    },
    set: (value: string) => {
      ext.value.timeoutAction = `transferTo:${value.trim()}`;
    },
  });
  const remindValues = computed<string[]>({
    get: () =>
      String(ext.value.remind ?? '')
        .split(/[,;]/)
        .map((item) => item.trim())
        .filter(Boolean),
    set: (values: string[]) => {
      if (values.length > 0) ext.value.remind = values.join(',');
      else delete ext.value.remind;
    },
  });
  const timeoutActionOptions = [
    {
      label: t('pages.workflow.mimic.approvalPanel.timeoutActionAutoPass'),
      value: 'autoPass',
    },
    {
      label: t('pages.workflow.mimic.approvalPanel.timeoutActionTransferTo'),
      value: 'transferTo',
    },
    {
      label: t('pages.workflow.mimic.approvalPanel.timeoutActionSuspend'),
      value: 'suspend',
    },
  ];
  const remindOptions = ['PT30M', 'PT1H', 'PT2H', 'PT1D'].map((value) => ({
    label: value,
    value,
  }));

  /** 允许发起人自审：组织类审批人默认剔除发起人本人（ext.AllowSelfApprove） */
  const allowSelf = computed({
    get: () =>
      ext.value.AllowSelfApprove === true ||
      ext.value.AllowSelfApprove === 'true',
    set: (value: boolean) => {
      if (value) ext.value.AllowSelfApprove = 'true';
      else delete ext.value.AllowSelfApprove;
    },
  });

  function clearTimeoutConfig() {
    delete ext.value.timeout;
    delete ext.value.timeoutAction;
    delete ext.value.remind;
    lastTimeout = '';
  }

  function handleApprovalType(value: 'manual' | 'timeout') {
    if (editor.disabled) return;
    if (value === 'manual') {
      if (!ext.value.timeout) return;
      Modal.confirm({
        title: t('pages.workflow.mimic.approvalPanel.closeTimeout'),
        content: t('pages.workflow.mimic.approvalPanel.closeTimeoutContent'),
        okText: t('pages.workflow.mimic.approvalPanel.close'),
        cancelText: t('pages.common.cancel'),
        onOk: clearTimeoutConfig,
      });
      return;
    }
    Modal.confirm({
      title: t('pages.workflow.mimic.approvalPanel.openTimeout'),
      content: t('pages.workflow.mimic.approvalPanel.openTimeoutContent', {
        action: timeoutActionDescription(),
      }),
      okText: t('pages.workflow.mimic.approvalPanel.confirmOpen'),
      cancelText: t('pages.common.cancel'),
      onOk: () => {
        if (!ext.value.timeout) ext.value.timeout = 'PT12H';
        if (!ext.value.timeoutAction) ext.value.timeoutAction = 'autoPass';
        lastTimeout = String(ext.value.timeout ?? '');
      },
    });
  }

  function handleTimeoutBlur() {
    const value = String(ext.value.timeout ?? '');
    if (editor.disabled) return;
    if (!value) {
      clearTimeoutConfig();
      return;
    }
    if (value === lastTimeout) return;
    const previous = lastTimeout;
    Modal.confirm({
      title: t('pages.workflow.mimic.approvalPanel.adjustTimeout'),
      content: t('pages.workflow.mimic.approvalPanel.adjustTimeoutContent', {
        value,
        action: timeoutActionDescription(),
      }),
      okText: t('pages.workflow.mimic.approvalPanel.confirm'),
      cancelText: t('pages.common.cancel'),
      onOk: () => {
        lastTimeout = value;
      },
      onCancel: () => {
        if (previous) ext.value.timeout = previous;
        else clearTimeoutConfig();
      },
    });
  }

  function setTimeoutAction(value: 'autoPass' | 'suspend' | 'transferTo') {
    ext.value.timeoutAction =
      value === 'transferTo' ? `transferTo:${timeoutTransferTo.value}` : value;
  }

  function changeTimeoutAction(value: unknown) {
    if (value === 'autoPass' || value === 'suspend' || value === 'transferTo') {
      setTimeoutAction(value);
    }
  }

  function timeoutActionDescription(): string {
    if (timeoutAction.value === 'suspend') {
      return t('pages.workflow.mimic.approvalPanel.timeoutSuspendDesc');
    }
    if (timeoutAction.value === 'transferTo') {
      return t('pages.workflow.mimic.approvalPanel.timeoutTransferDesc', {
        name:
          timeoutTransferTo.value ||
          t('pages.workflow.mimic.approvalPanel.timeoutTransferUnset'),
      });
    }
    return t('pages.workflow.mimic.approvalPanel.timeoutAutoPassDesc');
  }

  /** 用节点快照重置扩展表单（保留扩展目录用于白名单补全） */
  function resetExt(currentExt: Record<string, unknown>, list: ChildNodeVo[]) {
    ext.value = omitFieldPermission(initExtDefaults({ ...currentExt }, list));
    lastTimeout = String(ext.value.timeout ?? '');
  }

  return {
    allowSelf,
    changeTimeoutAction,
    clearTimeoutConfig,
    ext,
    handleApprovalType,
    handleTimeoutBlur,
    isTimeoutApproval,
    remindOptions,
    remindValues,
    resetExt,
    setTimeoutAction,
    timeoutAction,
    timeoutActionDescription,
    timeoutActionError,
    timeoutActionOptions,
    timeoutTransferTo,
  };
}

export type ApprovalExtensionApi = ReturnType<typeof useApprovalExtension>;
