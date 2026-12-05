<script setup lang="ts">
import type {
  ChildNodeVo,
  HandlerAuthVo,
  ListenerVo,
} from '@/api/workflow/designer/model';
import type {
  ApprovalStep,
  FieldPermissionRow,
  ListenerRow,
  VoteType,
} from '@mud/workflow/core';

import { computed, nextTick, onMounted, ref, watch } from 'vue';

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
  firstFieldError,
  formatNodeEventLabel,
  formBindingSummary,
  initExtDefaults,
  isKnownPermissionCode,
  joinListenerPath,
  joinListenerType,
  parseFieldPermissions,
  parseListenerRows,
  permissionFlagLabel,
} from '@mud/workflow/core';
import {
  Button,
  Checkbox,
  Input,
  InputNumber,
  Modal,
  RadioGroup,
  Select,
  TabPane,
  Tabs,
  Tag,
} from 'antdv-next';

import HandlerSelectModal from '../../handler/handler-select-modal.vue';
import ListenerRows from '../../property/listener-rows.vue';
import NodeExtList from '../../property/node-ext-list.vue';
import PersonRuleMenu from '../components/PersonRuleMenu.vue';
import {
  findApprovalStep,
  useFlowEditor,
} from '../composables/use-flow-editor';
import FieldPermissionEditor from './FieldPermissionEditor.vue';
import FormPermissionPanel from './FormPermissionPanel.vue';

defineOptions({ name: 'ApprovalNodePanel' });

const emit = defineEmits<{ done: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const editor = useFlowEditor();
const selection = editor.selection;
const issues = editor.issues;
const fieldDescriptors = computed(() => editor.fieldDescriptors.value);

const activeTab = ref('approver');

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

type FormMode = 'business' | 'follow' | 'none' | 'online';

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
const codeDraft = ref('');
const listeners = ref<ListenerVo[]>([]);
const rows = ref<ListenerRow[]>([]);
const ext = ref<Record<string, any>>({});
const extList = ref<ChildNodeVo[]>([]);
const extListComponent = ref<null | { validate?: () => Promise<boolean> }>(
  null,
);
const fieldPermissions = ref<FieldPermissionRow[]>([]);

const [SelectModal, selectModalApi] = useVbenModal({
  connectedComponent: HandlerSelectModal,
});

const voteTypeOptions = [
  { label: t('pages.workflow.mimic.approvalPanel.voteRatio'), value: 'ratio' },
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
const rejectOptions = computed(() => collectPreceding(stepId.value));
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

const knownExtList = computed(() =>
  extList.value.filter((item) => item.code && isKnownPermissionCode(item.code)),
);
const unknownExtList = computed(() =>
  extList.value.filter(
    (item) =>
      item.code !== FIELD_PERMISSION_EXT_CODE &&
      item.code !== 'AllowSelfApprove' &&
      (!item.code || !isKnownPermissionCode(item.code)),
  ),
);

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
  const text = String((Array.isArray(raw) ? raw[0] : raw) ?? 'autoPass').trim();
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

function openSelect(tab?: string) {
  if (editor.openHandlerPicker) {
    editor.openHandlerPicker(stepId.value, tab);
    return;
  }
  selectModalApi.setData({
    selected: flags.value.map((flag) => ({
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
  commitStep((target) => {
    target.permissionFlag = values;
  });
}

function handleCodeBlur() {
  const current = step.value?.id ?? '';
  const value = codeDraft.value.trim();
  if (!value || value === current) {
    codeDraft.value = current;
    return;
  }
  Modal.confirm({
    title: t('pages.workflow.mimic.approvalPanel.codeTitle'),
    content: t('pages.workflow.mimic.approvalPanel.codeContent'),
    okText: t('pages.workflow.mimic.approvalPanel.modify'),
    cancelText: t('pages.common.cancel'),
    onOk: () => editor.renameCode(current, value),
    onCancel: () => {
      codeDraft.value = current;
    },
  });
}

function handleRemove() {
  if (!step.value) return;
  Modal.confirm({
    title: t('pages.workflow.mimic.approvalPanel.deleteTitle'),
    content: t('pages.workflow.mimic.approvalPanel.deleteContent', {
      name:
        step.value.name || t('pages.workflow.mimic.approvalPanel.unnamedNode'),
    }),
    okText: t('pages.common.delete'),
    okType: 'danger',
    cancelText: t('pages.common.cancel'),
    onOk: () => editor.remove(step.value!.id),
  });
}

let lastTimeout = '';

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

/** 节点事件只读提示：保存不丢配置 */
const nodeEventLabel = computed(() => formatNodeEventLabel(step.value?.event));

let initialized = false;

watch(
  rows,
  (value) => {
    if (!initialized) return;
    const id = stepId.value;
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
    const id = stepId.value;
    editor.commit(
      (draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (!target) return;
        const next = { ...value };
        // 字段权限由独立编辑器维护，这里保留文档中的最新值，避免被扩展属性保存覆盖
        const fieldPermission = target.ext?.[FIELD_PERMISSION_EXT_CODE];
        if (fieldPermission === undefined) {
          delete next[FIELD_PERMISSION_EXT_CODE];
        } else {
          next[FIELD_PERMISSION_EXT_CODE] = fieldPermission;
        }
        target.ext = next;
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
    const id = stepId.value;
    const map = buildFieldPermissionMap(rows);
    editor.commit(
      (draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (!target) return;
        const next = { ...(target.ext ?? {}) };
        if (Object.keys(map).length === 0) {
          delete next[FIELD_PERMISSION_EXT_CODE];
        } else {
          next[FIELD_PERMISSION_EXT_CODE] = JSON.stringify(map);
        }
        target.ext = next;
      },
      { historyKey: `approval.fieldPermission.${id}` },
    );
  },
  { deep: true },
);

async function syncStep(resetTab = false) {
  const current = step.value;
  if (!current) return;
  initialized = false;
  if (resetTab) activeTab.value = 'approver';
  codeDraft.value = current.id;
  rows.value = parseListenerRows(current.listenerType, current.listenerPath);
  if (rows.value.length === 0) rows.value = [{}];
  ext.value = initExtDefaults({ ...(current.ext ?? {}) }, extList.value);
  delete ext.value[FIELD_PERMISSION_EXT_CODE];
  fieldPermissions.value = parseFieldPermissions(
    current.ext?.[FIELD_PERMISSION_EXT_CODE],
  );
  lastTimeout = String(ext.value.timeout ?? '');

  // 已选办理人名称回显（父级 nameMap 可能尚未刷新）
  const selected = current.permissionFlag.filter(Boolean);
  if (selected.length > 0) {
    try {
      const feedback = await handlerFeedback(selected);
      editor.nameMap.value = {
        ...editor.nameMap.value,
        ...Object.fromEntries(
          feedback
            .filter((item) => item.handlerName)
            .map((item) => [item.storageId, item.handlerName!]),
        ),
      };
    } catch {
      // 回显失败不影响编辑
    }
  }
  await nextTick();
  initialized = true;
}

watch(stepId, () => {
  void syncStep(true);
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
  if (timeoutActionError.value) return false;
  return (await extListComponent.value?.validate?.()) ?? true;
}

defineExpose({ validate });

function collectPreceding(
  targetId: string,
): { label: string; value: string }[] {
  const applicant = editor.document.value.applicant;
  const applicantOption = {
    label: applicant.name || t('pages.workflow.mimic.approvalPanel.applicant'),
    value: applicant.id,
  };
  if (!targetId) return [applicantOption];

  const result: { label: string; value: string }[] = [];
  function walk(
    steps: typeof editor.document.value.steps,
    acc: { label: string; value: string }[],
  ): boolean {
    for (const item of steps) {
      if (item.id === targetId) {
        result.push(...acc);
        return true;
      }
      if (item.kind === 'approval') {
        acc.push({ label: item.name, value: item.id });
        continue;
      }
      for (const branch of item.branches) {
        if (walk(branch.steps, [...acc])) return true;
      }
    }
    return false;
  }
  walk(editor.document.value.steps, [applicantOption]);
  return result.length > 0 ? result : [applicantOption];
}
</script>

<template>
  <div v-if="step" class="flex h-full min-h-0 flex-col">
    <div class="flex shrink-0 items-center gap-2">
      <Input
        v-model:value="name"
        size="small"
        class="!font-medium"
        :disabled="editor.disabled"
        :status="nameError ? 'error' : undefined"
        :placeholder="$t('pages.workflow.mimic.approvalPanel.nodeName')"
      />
      <Tag v-if="errorCount > 0" color="red" class="!m-0 shrink-0">
        {{
          $t('pages.workflow.mimic.approvalPanel.issueCount', {
            count: errorCount,
          })
        }}
      </Tag>
    </div>
    <span v-if="nameError" class="text-xs text-red-500">{{ nameError }}</span>

    <Tabs
      v-model:active-key="activeTab"
      size="small"
      class="mt-2 min-h-0 flex-1 overflow-y-auto"
    >
      <TabPane
        key="approver"
        :tab="$t('pages.workflow.mimic.approvalPanel.tabApprover')"
      >
        <div class="flex flex-col gap-4 pt-1">
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.approvalPanel.approvalType')
            }}</span>
            <RadioGroup
              :value="isTimeoutApproval ? 'timeout' : 'manual'"
              option-type="button"
              button-style="solid"
              :disabled="editor.disabled"
              :options="[
                {
                  label: $t('pages.workflow.mimic.approvalPanel.manual'),
                  value: 'manual',
                },
                {
                  label: $t('pages.workflow.mimic.approvalPanel.timeout'),
                  value: 'timeout',
                },
              ]"
              @update:value="(value: any) => handleApprovalType(value)"
            />
            <Input
              v-if="isTimeoutApproval"
              v-model:value="ext.timeout"
              size="small"
              :disabled="editor.disabled"
              :placeholder="
                $t('pages.workflow.mimic.approvalPanel.timeoutPlaceholder')
              "
              @blur="handleTimeoutBlur"
            />
            <div v-if="isTimeoutApproval" class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">{{
                $t('pages.workflow.mimic.approvalPanel.timeoutAction')
              }}</span>
              <Select
                :value="timeoutAction"
                :options="timeoutActionOptions"
                size="small"
                :disabled="editor.disabled"
                @update:value="changeTimeoutAction"
              />
              <span class="text-muted-foreground text-xs">
                {{ timeoutActionDescription() }}
              </span>
            </div>
            <div v-if="isTimeoutApproval && timeoutAction === 'transferTo'">
              <Input
                v-model:value="timeoutTransferTo"
                size="small"
                :disabled="editor.disabled"
                :status="timeoutActionError ? 'error' : undefined"
                :placeholder="
                  $t(
                    'pages.workflow.mimic.approvalPanel.timeoutTransferPlaceholder',
                  )
                "
              />
            </div>
            <span v-if="timeoutActionError" class="text-destructive text-xs">
              {{ timeoutActionError }}
            </span>
            <div v-if="isTimeoutApproval" class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">{{
                $t('pages.workflow.mimic.approvalPanel.remind')
              }}</span>
              <Select
                v-model:value="remindValues"
                :options="remindOptions"
                mode="tags"
                size="small"
                :disabled="editor.disabled"
                :placeholder="
                  $t('pages.workflow.mimic.approvalPanel.remindPlaceholder')
                "
              />
              <span class="text-muted-foreground text-xs">
                {{ $t('pages.workflow.mimic.approvalPanel.remindHint') }}
              </span>
            </div>
          </div>

          <div class="flex flex-col gap-2">
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.approvalPanel.approver')
            }}</span>
            <PersonRuleMenu
              :disabled="editor.disabled"
              :field-descriptors="fieldDescriptors"
              :selected="flags"
              @add="addRuleFlag"
              @level="openLevelDialog"
              @pick="openSelect"
            />
            <div class="flex flex-wrap items-center gap-1">
              <Tag
                v-for="(flag, index) in flags"
                :key="`${flag}-${index}`"
                :closable="!editor.disabled"
                @close="removeFlag(index)"
              >
                {{ permissionFlagLabel(flag, editor.nameMap.value) }}
              </Tag>
              <span v-if="flags.length === 0" class="text-xs text-red-500">
                {{ $t('pages.workflow.mimic.approvalPanel.noApprover') }}
              </span>
            </div>
            <div v-if="!editor.disabled" class="flex gap-2">
              <Button size="small" type="primary" @click="openSelect()">
                {{ $t('pages.workflow.mimic.approvalPanel.addApprover') }}
              </Button>
            </div>
            <div class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">{{
                $t('pages.workflow.mimic.approvalPanel.allowSelf')
              }}</span>
              <RadioGroup
                :value="allowSelf ? 'allow' : 'deny'"
                option-type="button"
                button-style="solid"
                :disabled="editor.disabled"
                :options="[
                  {
                    label: $t('pages.workflow.mimic.approvalPanel.deny'),
                    value: 'deny',
                  },
                  {
                    label: $t('pages.workflow.mimic.approvalPanel.allow'),
                    value: 'allow',
                  },
                ]"
                @update:value="(value: any) => (allowSelf = value === 'allow')"
              />
              <span class="text-muted-foreground text-xs">
                {{ $t('pages.workflow.mimic.approvalPanel.allowSelfHint') }}
              </span>
            </div>
            <span v-if="permissionError" class="text-xs text-red-500">
              {{ permissionError }}
            </span>
          </div>

          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.approvalPanel.multiApprove')
            }}</span>
            <RadioGroup
              v-model:value="collaborativeWay"
              :disabled="editor.disabled"
              option-type="button"
              button-style="solid"
              :options="[
                {
                  label: $t('pages.workflow.mimic.approvalPanel.orSign'),
                  value: 'or',
                },
                {
                  label: $t('pages.workflow.mimic.approvalPanel.countersign'),
                  value: 'countersign',
                },
                {
                  label: $t('pages.workflow.mimic.approvalPanel.vote'),
                  value: 'vote',
                },
                {
                  label: $t('pages.workflow.mimic.approvalPanel.sequence'),
                  value: 'sequence',
                },
              ]"
            />
          </div>

          <div v-if="collaborativeWay === 'vote'" class="flex flex-col gap-2">
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.approvalPanel.voteStrategy')
            }}</span>
            <Select
              v-model:value="voteType"
              :options="voteTypeOptions"
              :disabled="editor.disabled"
            />
            <Input
              v-model:value="voteValue"
              :disabled="editor.disabled"
              :status="voteError ? 'error' : undefined"
              :placeholder="
                voteType === 'ratio'
                  ? $t(
                      'pages.workflow.mimic.approvalPanel.voteRatioPlaceholder',
                    )
                  : voteType === 'expression'
                    ? $t(
                        'pages.workflow.mimic.approvalPanel.voteExpressionPlaceholder',
                      )
                    : $t(
                        'pages.workflow.mimic.approvalPanel.votePositiveInteger',
                      )
              "
            />
            <span v-if="voteError" class="text-xs text-red-500">
              {{ voteError }}
            </span>
          </div>

          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.approvalPanel.rejectTo')
            }}</span>
            <Select
              v-model:value="rejectTo"
              :options="rejectOptions"
              :disabled="editor.disabled"
              allow-clear
              :placeholder="
                $t('pages.workflow.mimic.approvalPanel.rejectPlaceholder')
              "
            />
          </div>
        </div>
      </TabPane>

      <TabPane
        key="permission"
        :tab="$t('pages.workflow.mimic.approvalPanel.tabPermission')"
      >
        <div class="pt-1">
          <FormPermissionPanel
            :items="knownExtList"
            :model-value="ext"
            :disabled="editor.disabled"
            @update:model-value="(value: Record<string, any>) => (ext = value)"
          />
        </div>
      </TabPane>

      <TabPane
        key="advanced"
        :tab="$t('pages.workflow.mimic.approvalPanel.tabAdvanced')"
      >
        <div class="flex flex-col gap-4 pt-1">
          <FieldPermissionEditor
            v-model="fieldPermissions"
            :field-descriptors="fieldDescriptors"
            :disabled="editor.disabled"
          />
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.approvalPanel.nodeCode')
            }}</span>
            <Input
              v-model:value="codeDraft"
              :disabled="editor.disabled"
              :status="codeError ? 'error' : undefined"
              @blur="handleCodeBlur"
            />
            <span v-if="codeError" class="text-xs text-red-500">
              {{ codeError }}
            </span>
          </div>

          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.approvalPanel.nodeForm')
            }}</span>
            <Select
              :value="formMode"
              :options="formModeOptions"
              :disabled="editor.disabled"
              @update:value="changeFormMode"
            />
            <Input
              v-if="formMode === 'business'"
              v-model:value="businessRoute"
              :disabled="editor.disabled"
              :status="formBindingError ? 'error' : undefined"
              :placeholder="
                $t(
                  'pages.workflow.mimic.approvalPanel.businessRoutePlaceholder',
                )
              "
            />
            <span
              v-if="formMode === 'online' && defaultOnlineBinding"
              class="text-muted-foreground text-xs"
            >
              {{ formBindingSummary(defaultOnlineBinding) }}
            </span>
            <span
              v-if="formMode === 'follow'"
              class="text-muted-foreground text-xs"
            >
              {{ $t('pages.workflow.mimic.approvalPanel.followHint') }}
            </span>
            <span
              v-if="formMode === 'none'"
              class="text-muted-foreground text-xs"
            >
              {{ $t('pages.workflow.mimic.approvalPanel.noneHint') }}
            </span>
            <span v-if="formBindingError" class="text-xs text-red-500">
              {{ formBindingError }}
            </span>
          </div>

          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.approvalPanel.customPermission')
            }}</span>
            <div class="flex gap-2">
              <Input
                v-model:value="flagInput"
                size="small"
                :disabled="editor.disabled"
                :placeholder="
                  $t(
                    'pages.workflow.mimic.approvalPanel.customPermissionPlaceholder',
                  )
                "
                @press-enter="addFlag"
              />
              <Button size="small" :disabled="editor.disabled" @click="addFlag">
                {{ $t('pages.workflow.mimic.approvalPanel.add') }}
              </Button>
            </div>
            <span class="text-muted-foreground text-xs">
              {{
                $t('pages.workflow.mimic.approvalPanel.customPermissionHint')
              }}
            </span>
          </div>

          <div
            v-if="nodeEventLabel"
            class="rounded border border-dashed px-2 py-1 text-xs opacity-70"
          >
            {{
              $t('pages.workflow.mimic.approvalPanel.eventHint', {
                label: nodeEventLabel,
              })
            }}
          </div>

          <div class="flex flex-col gap-2">
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.approvalPanel.listener')
            }}</span>
            <ListenerRows
              :rows="rows"
              :disabled="editor.disabled"
              :listeners="listeners"
            />
          </div>

          <div v-if="unknownExtList.length > 0" class="flex flex-col gap-2">
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.approvalPanel.otherExt')
            }}</span>
            <NodeExtList
              ref="extListComponent"
              v-model="ext"
              :form-list="unknownExtList"
              :disabled="editor.disabled"
            />
          </div>
        </div>
      </TabPane>
    </Tabs>

    <div
      class="bg-card sticky bottom-0 mt-auto flex shrink-0 items-center justify-between gap-2 border-t pt-3"
    >
      <Button v-if="!editor.disabled" danger @click="handleRemove">
        {{ $t('pages.workflow.mimic.approvalPanel.deleteNode') }}
      </Button>
      <span v-else />
      <Button type="primary" @click="emit('done')">{{
        $t('pages.workflow.mimic.approvalPanel.done')
      }}</Button>
    </div>

    <SelectModal @finish="handleUserSelect" />

    <Modal
      v-model:open="levelOpen"
      :title="$t('pages.workflow.mimic.approvalPanel.levelTitle')"
      :ok-text="$t('pages.workflow.mimic.approvalPanel.add')"
      :cancel-text="$t('pages.common.cancel')"
      @ok="confirmLevel"
    >
      <div class="flex flex-col gap-3">
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.approvalPanel.levelSource')
          }}</span>
          <RadioGroup
            v-model:value="levelSource"
            option-type="button"
            button-style="solid"
            :options="[
              {
                label: $t('pages.workflow.mimic.approvalPanel.levelDept'),
                value: 'dept',
              },
              {
                label: $t('pages.workflow.mimic.approvalPanel.levelManager'),
                value: 'manager',
              },
            ]"
          />
        </div>
        <div class="flex items-center gap-2">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.approvalPanel.levelStart')
          }}</span>
          <InputNumber v-model:value="levelStart" :min="1" :max="99" />
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.approvalPanel.levelEnd')
          }}</span>
          <InputNumber
            v-model:value="levelEnd"
            :disabled="levelUnbounded"
            :min="levelStart"
            :max="99"
          />
          <Checkbox v-model:checked="levelUnbounded">{{
            $t('pages.workflow.mimic.approvalPanel.levelUnbounded')
          }}</Checkbox>
        </div>
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.workflow.mimic.approvalPanel.levelHint') }}
        </span>
      </div>
    </Modal>
  </div>
</template>
