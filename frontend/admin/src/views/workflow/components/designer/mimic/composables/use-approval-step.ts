import type { ApprovalStep, VoteType } from '@mud/workflow/core';

import type { FlowEditorContext } from './use-flow-editor';

import { computed, ref } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { firstFieldError } from '@mud/workflow/core';

import { collectPreceding } from './preceding-options';
import { findApprovalStep } from './use-flow-editor';

type Translate = (key: string, args?: Record<string, unknown>) => string;

export type FormMode = 'business' | 'follow' | 'none' | 'online';

/**
 * 审批节点基础字段：名称、表单绑定、会签方式、票决、驳回目标与办理人标记。
 * 所有写操作经 editor.commit 进入文档草稿，保持撤销栈统一。
 */
export function useApprovalStep(editor: FlowEditorContext) {
  const { t } = useI18n() as unknown as { t: Translate };

  const selection = editor.selection;
  const issues = editor.issues;

  const step = computed(() => {
    if (selection.value.type !== 'step') return null;
    return findApprovalStep(editor.document.value.steps, selection.value.id);
  });

  const stepId = computed(() => (step.value ? step.value.id : ''));

  const name = computed({
    get: () => step.value?.name ?? '',
    set: (value: string) => {
      const id = stepId.value;
      editor.commit(
        (draft) => {
          const target = findApprovalStep(draft.steps, id);
          if (target) target.name = value;
        },
        { historyKey: `approval.name.${id}` },
      );
    },
  });

  /**
   * 节点表单绑定：
   * - follow：不写 formBinding，跟随流程定义级绑定
   * - online：显式复制流程默认在线表单的精确版本
   * - business：仅写业务 route
   * - none：显式写 null，不跟随流程表单
   */
  const formMode = computed<FormMode>(() => {
    const binding = step.value?.formBinding;
    if (binding === undefined) return 'follow';
    if (binding === null || binding.kind === 'NONE') return 'none';
    return binding.kind === 'ONLINE' ? 'online' : 'business';
  });
  const defaultOnlineBinding = computed(() => {
    const binding = editor.document.value.formBinding;
    return binding?.kind === 'ONLINE' ? binding : null;
  });
  const formModeOptions = computed(() => [
    {
      label: t('pages.workflow.mimic.approvalPanel.formFollow'),
      value: 'follow',
    },
    {
      label: t('pages.workflow.mimic.approvalPanel.formBusiness'),
      value: 'business',
    },
    {
      label: t('pages.workflow.mimic.approvalPanel.formOnline'),
      value: 'online',
      disabled: defaultOnlineBinding.value === null,
    },
    { label: t('pages.workflow.mimic.approvalPanel.formNone'), value: 'none' },
  ]);
  const businessRoute = computed({
    get: () =>
      step.value?.formBinding?.kind === 'BUSINESS'
        ? step.value.formBinding.route
        : '',
    set: (value: string) => {
      const id = stepId.value;
      editor.commit(
        (draft) => {
          const target = findApprovalStep(draft.steps, id);
          if (target) {
            target.formBinding = { kind: 'BUSINESS', route: value.trim() };
          }
        },
        { historyKey: `approval.formBinding.route.${id}` },
      );
    },
  });
  const formBindingError = computed(() =>
    firstFieldError(issues.value, stepId.value, 'formBinding'),
  );

  function setFormMode(mode: FormMode) {
    const id = stepId.value;
    editor.commit(
      (draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (!target) return;
        if (mode === 'follow') {
          delete target.formBinding;
          return;
        }
        if (mode === 'none') {
          target.formBinding = null;
          return;
        }
        if (mode === 'online') {
          const binding = draft.formBinding;
          if (binding?.kind === 'ONLINE') {
            target.formBinding = { ...binding };
          }
          return;
        }
        const current = target.formBinding;
        target.formBinding = {
          kind: 'BUSINESS',
          route: current?.kind === 'BUSINESS' ? current.route : '',
        };
      },
      { historyKey: `approval.formBinding.${id}` },
    );
  }

  function changeFormMode(value: unknown) {
    if (
      value === 'follow' ||
      value === 'none' ||
      value === 'online' ||
      value === 'business'
    ) {
      setFormMode(value);
    }
  }

  const collaborativeWay = computed({
    get: () => step.value?.collaborativeWay ?? 'or',
    set: (value: string) => {
      const id = stepId.value;
      editor.commit((draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (!target) return;
        target.collaborativeWay = value as typeof target.collaborativeWay;
        if (value === 'vote' && !target.vote) {
          target.vote = { type: 'ratio', value: '50' };
        }
      });
    },
  });

  const voteType = computed({
    get: () => step.value?.vote?.type ?? 'ratio',
    set: (value: VoteType) => {
      const id = stepId.value;
      editor.commit((draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (!target) return;
        target.vote = {
          type: value,
          value: value === 'ratio' ? '50' : value === 'expression' ? '' : '1',
        };
      });
    },
  });

  const voteValue = computed({
    get: () => step.value?.vote?.value ?? '',
    set: (value: string) => {
      const id = stepId.value;
      editor.commit(
        (draft) => {
          const target = findApprovalStep(draft.steps, id);
          if (!target) return;
          target.vote = {
            type: target.vote?.type ?? 'ratio',
            value,
          };
        },
        { historyKey: `approval.vote.${id}` },
      );
    },
  });

  const rejectTo = computed({
    get: () => step.value?.rejectTo ?? undefined,
    set: (value: string | undefined) => {
      const id = stepId.value;
      editor.commit((draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (!target) return;
        if (value) target.rejectTo = value;
        else delete target.rejectTo;
      });
    },
  });

  const flagInput = ref('');

  const voteTypeOptions = [
    {
      label: t('pages.workflow.mimic.approvalPanel.voteRatio'),
      value: 'ratio',
    },
    {
      label: t('pages.workflow.mimic.approvalPanel.votePassCount'),
      value: 'passCount',
    },
    {
      label: t('pages.workflow.mimic.approvalPanel.voteRejectCount'),
      value: 'rejectCount',
    },
    {
      label: t('pages.workflow.mimic.approvalPanel.voteExpression'),
      value: 'expression',
    },
  ];

  const flags = computed(() => step.value?.permissionFlag ?? []);

  function commitStep(mutator: (target: ApprovalStep) => void) {
    const id = stepId.value;
    editor.commit((draft) => {
      const target = findApprovalStep(draft.steps, id);
      if (target) mutator(target);
    });
  }

  function removeFlag(index: number) {
    commitStep((target) => {
      target.permissionFlag.splice(index, 1);
    });
  }

  function addFlag() {
    const value = flagInput.value.trim();
    if (!value) return;
    commitStep((target) => {
      if (!target.permissionFlag.includes(value)) {
        target.permissionFlag.push(value);
      }
    });
    flagInput.value = '';
  }

  function addRuleFlag(flag: string) {
    commitStep((target) => {
      if (!target.permissionFlag.includes(flag)) {
        target.permissionFlag.push(flag);
      }
    });
  }

  /** 逐级审批配置弹窗 */
  const levelOpen = ref(false);
  const levelSource = ref<'dept' | 'manager'>('dept');
  const levelStart = ref(1);
  const levelEnd = ref(3);
  const levelUnbounded = ref(false);

  function openLevelDialog() {
    levelOpen.value = true;
  }

  function confirmLevel() {
    const start = Math.max(1, Math.trunc(levelStart.value || 1));
    const end = levelUnbounded.value
      ? '*'
      : String(Math.max(start, Math.trunc(levelEnd.value || start)));
    addRuleFlag(`level:${levelSource.value}:${start}..${end}`);
    levelOpen.value = false;
  }

  const errors = computed(() =>
    issues.value.filter(
      (issue) => issue.level === 'error' && issue.stepId === stepId.value,
    ),
  );
  const errorCount = computed(() => errors.value.length);
  const nameError = computed(() =>
    firstFieldError(issues.value, stepId.value, 'name'),
  );
  const codeError = computed(() =>
    firstFieldError(issues.value, stepId.value, 'code'),
  );
  const permissionError = computed(() =>
    firstFieldError(issues.value, stepId.value, 'permissionFlag'),
  );
  const voteError = computed(() =>
    firstFieldError(issues.value, stepId.value, 'vote'),
  );

  const rejectOptions = computed(() =>
    collectPreceding(editor.document.value, stepId.value, t),
  );

  return {
    addFlag,
    addRuleFlag,
    businessRoute,
    changeFormMode,
    codeError,
    collaborativeWay,
    confirmLevel,
    errorCount,
    errors,
    flagInput,
    flags,
    formBindingError,
    formMode,
    formModeOptions,
    levelEnd,
    levelOpen,
    levelSource,
    levelStart,
    levelUnbounded,
    name,
    nameError,
    openLevelDialog,
    permissionError,
    rejectOptions,
    rejectTo,
    removeFlag,
    step,
    stepId,
    voteError,
    voteType,
    voteTypeOptions,
    voteValue,
  };
}

export type ApprovalStepApi = ReturnType<typeof useApprovalStep>;
