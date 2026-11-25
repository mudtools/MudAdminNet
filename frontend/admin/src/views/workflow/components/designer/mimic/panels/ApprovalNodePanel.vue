<script setup lang="ts">
import type {
  ChildNodeVo,
  HandlerAuthVo,
  ListenerVo,
} from '@/api/workflow/designer/model';

import type { ListenerRow } from '../../property/property-format';
import type {
  ApprovalStep,
  FieldPermissionRow,
  VoteType,
} from '../model/types';

import { computed, nextTick, onMounted, ref, watch } from 'vue';

import {
  handlerFeedback,
  listenerList,
  nodeExt,
} from '@/api/workflow/designer';
import { flowFormFields } from '@/api/workflow/form';
import { useVbenModal } from '@/components';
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
import {
  formatNodeEventLabel,
  initExtDefaults,
  isKnownPermissionCode,
  joinListenerPath,
  joinListenerType,
  parseListenerRows,
} from '../../property/property-format';
import PersonRuleMenu from '../components/PersonRuleMenu.vue';
import {
  findApprovalStep,
  useFlowEditor,
} from '../composables/use-flow-editor';
import {
  buildFieldPermissionMap,
  FIELD_PERMISSION_EXT_CODE,
  parseFieldPermissions,
} from '../model/field-permission';
import { firstFieldError } from '../model/issues';
import { permissionFlagLabel } from '../model/summary';
import FieldPermissionEditor from './FieldPermissionEditor.vue';
import FormPermissionPanel from './FormPermissionPanel.vue';

defineOptions({ name: 'ApprovalNodePanel' });

const emit = defineEmits<{ done: [] }>();

const editor = useFlowEditor();
const selection = editor.selection;
const issues = editor.issues;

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

const formPath = computed({
  get: () => step.value?.formPath ?? '',
  set: (value: string) => {
    const id = stepId.value;
    editor.commit(
      (draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (target) target.formPath = value;
      },
      { historyKey: `approval.formPath.${id}` },
    );
  },
});

/**
 * 节点表单绑定三态：
 * - follow：跟随流程定义级绑定（序列化不写 formCustom）
 * - business：业务表单（写 N + 业务路由）
 * - online：在线表单（写 Y + 表单库 id）
 */
const formMode = computed<'business' | 'follow' | 'online'>(() => {
  const mode = step.value?.formCustom;
  if (mode === 'Y') return 'online';
  if (mode === 'N') return 'business';
  return 'follow';
});

const formModeOptions = computed(() => [
  { label: '跟随流程', value: 'follow' },
  { label: '业务表单', value: 'business' },
  {
    label: '在线表单（沿用流程默认表单）',
    value: 'online',
    disabled: editor.document.value.formCustom !== 'Y',
  },
]);

const defaultFormId = computed(() =>
  editor.document.value.formCustom === 'Y'
    ? (editor.document.value.formPath ?? '')
    : '',
);
const publishedFormOptions = computed(() =>
  defaultFormId.value
    ? [{ label: '流程默认在线表单', value: defaultFormId.value }]
    : [],
);
const formFieldOptions = ref<{ label: string; value: string }[]>([]);
const formServerOwnedFields = ref<string[]>([]);

function setFormMode(mode: 'business' | 'follow' | 'online') {
  const id = stepId.value;
  editor.commit(
    (draft) => {
      const target = findApprovalStep(draft.steps, id);
      if (!target) return;
      if (mode === 'follow') {
        target.formCustom = '';
        target.formPath = '';
        return;
      }
      target.formCustom = mode === 'business' ? 'N' : 'Y';
      if (mode === 'online') {
        target.formPath = editor.document.value.formPath ?? '';
        return;
      }
      // 切换为业务表单时清空旧表单 id
      if (/^\d+$/.test(target.formPath ?? '')) {
        target.formPath = '';
      }
    },
    { historyKey: `approval.formCustom.${id}` },
  );
  if (mode === 'online' && !editor.document.value.formPath) {
    return;
  }
}

async function loadFields(formId: string) {
  if (!formId || !/^\d+$/.test(formId)) {
    formFieldOptions.value = [];
    formServerOwnedFields.value = [];
    return;
  }
  const fields = await flowFormFields(formId);
  formFieldOptions.value = (fields ?? [])
    .filter((field) => field.path)
    .map((field) => ({
      label: `${field.title ?? field.path} (${field.path})`,
      value: field.path!,
    }));
  // 单据编号等托管字段只允许配置隐藏
  formServerOwnedFields.value = (fields ?? [])
    .filter((field) => field.path && field.serverOwned)
    .map((field) => field.path!);
}

watch(
  () => [formMode.value, defaultFormId.value],
  ([mode, formId]) => {
    if (mode === 'online') void loadFields(String(formId ?? ''));
  },
  { immediate: true },
);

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
  { label: '通过率', value: 'ratio' },
  { label: '固定通过人数', value: 'passCount' },
  { label: '固定驳回人数', value: 'rejectCount' },
  { label: '表达式', value: 'expression' },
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
    return text.slice('transferTo:'.length).trim() ? '' : '转办目标不能为空';
  }
  return timeoutAction.value ? '' : '超时处理策略非法';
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
  { label: '自动通过', value: 'autoPass' },
  { label: '转办给指定办理人', value: 'transferTo' },
  { label: '挂起流程', value: 'suspend' },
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
    return '系统将挂起流程，并通知办理人与发起人进行人工处理';
  }
  if (timeoutAction.value === 'transferTo') {
    return `系统将任务转办给「${timeoutTransferTo.value || '未指定办理人'}」后继续流转`;
  }
  return '系统将自动通过该节点并沿审批通过继续流转';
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
    title: '修改节点编码',
    content:
      '节点编码用于事件与跳转关联；修改后已配置的事件可能不再匹配。确认修改？',
    okText: '修改',
    cancelText: '取消',
    onOk: () => editor.renameCode(current, value),
    onCancel: () => {
      codeDraft.value = current;
    },
  });
}

function handleRemove() {
  if (!step.value) return;
  Modal.confirm({
    title: '删除审批节点',
    content: `确认删除「${step.value.name || '未命名节点'}」？删除后可通过撤销恢复。`,
    okText: '删除',
    okType: 'danger',
    cancelText: '取消',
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
      title: '关闭超时处理',
      content: '关闭后该节点需人工办理，确认关闭？',
      okText: '关闭',
      cancelText: '取消',
      onOk: clearTimeoutConfig,
    });
    return;
  }
  Modal.confirm({
    title: '开启超时处理',
    content: `到达设定时长后，${timeoutActionDescription()}。确认开启？`,
    okText: '确认开启',
    cancelText: '取消',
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
    title: '调整超时处理',
    content: `到达设定时长（${value}）后，${timeoutActionDescription()}。确认修改？`,
    okText: '确认',
    cancelText: '取消',
    onOk: () => {
      lastTimeout = value;
    },
    onCancel: () => {
      if (previous) ext.value.timeout = previous;
      else clearTimeoutConfig();
    },
  });
}

/** 节点事件只读提示（W-04 / ADR-12）：保存不丢配置 */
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
    label: applicant.name || '发起人',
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
        placeholder="节点名称"
      />
      <Tag v-if="errorCount > 0" color="red" class="!m-0 shrink-0">
        {{ errorCount }} 个问题
      </Tag>
    </div>
    <span v-if="nameError" class="text-xs text-red-500">{{ nameError }}</span>

    <Tabs
      v-model:active-key="activeTab"
      size="small"
      class="mt-2 min-h-0 flex-1 overflow-y-auto"
    >
      <TabPane key="approver" tab="设置审批人">
        <div class="flex flex-col gap-4 pt-1">
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">审批类型</span>
            <RadioGroup
              :value="isTimeoutApproval ? 'timeout' : 'manual'"
              option-type="button"
              button-style="solid"
              :disabled="editor.disabled"
              :options="[
                { label: '人工审批', value: 'manual' },
                { label: '超时处理', value: 'timeout' },
              ]"
              @update:value="(value: any) => handleApprovalType(value)"
            />
            <Input
              v-if="isTimeoutApproval"
              v-model:value="ext.timeout"
              size="small"
              :disabled="editor.disabled"
              placeholder="ISO-8601 时长，如 PT12H / P1D"
              @blur="handleTimeoutBlur"
            />
            <div v-if="isTimeoutApproval" class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">超时动作</span>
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
                placeholder="指定办理人标识，如用户 ID 或 role:角色编码"
              />
            </div>
            <span v-if="timeoutActionError" class="text-destructive text-xs">
              {{ timeoutActionError }}
            </span>
            <div v-if="isTimeoutApproval" class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">提前提醒</span>
              <Select
                v-model:value="remindValues"
                :options="remindOptions"
                mode="tags"
                size="small"
                :disabled="editor.disabled"
                placeholder="选择或输入 ISO-8601 时长"
              />
              <span class="text-muted-foreground text-xs">
                提醒时长必须小于超时时长，多个值用逗号分隔。
              </span>
            </div>
          </div>

          <div class="flex flex-col gap-2">
            <span class="text-muted-foreground text-xs">审批人</span>
            <PersonRuleMenu
              :disabled="editor.disabled"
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
                请至少设置一名审批人
              </span>
            </div>
            <div v-if="!editor.disabled" class="flex gap-2">
              <Button size="small" type="primary" @click="openSelect()">
                添加审批人
              </Button>
            </div>
            <div class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">发起人自审</span>
              <RadioGroup
                :value="allowSelf ? 'allow' : 'deny'"
                option-type="button"
                button-style="solid"
                :disabled="editor.disabled"
                :options="[
                  { label: '不允许', value: 'deny' },
                  { label: '允许', value: 'allow' },
                ]"
                @update:value="(value: any) => (allowSelf = value === 'allow')"
              />
              <span class="text-muted-foreground text-xs">
                直属上级/部门负责人/逐级审批默认剔除发起人本人
              </span>
            </div>
            <span v-if="permissionError" class="text-xs text-red-500">
              {{ permissionError }}
            </span>
          </div>

          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">多人审批</span>
            <RadioGroup
              v-model:value="collaborativeWay"
              :disabled="editor.disabled"
              option-type="button"
              button-style="solid"
              :options="[
                { label: '或签', value: 'or' },
                { label: '会签', value: 'countersign' },
                { label: '票签', value: 'vote' },
                { label: '顺签', value: 'sequence' },
              ]"
            />
          </div>

          <div v-if="collaborativeWay === 'vote'" class="flex flex-col gap-2">
            <span class="text-muted-foreground text-xs">票签策略</span>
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
                  ? '通过率 0.001-100'
                  : voteType === 'expression'
                    ? '如 spel@@#{#pass > 1}'
                    : '正整数'
              "
            />
            <span v-if="voteError" class="text-xs text-red-500">
              {{ voteError }}
            </span>
          </div>

          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">驳回至</span>
            <Select
              v-model:value="rejectTo"
              :options="rejectOptions"
              :disabled="editor.disabled"
              allow-clear
              placeholder="默认为发起人"
            />
          </div>
        </div>
      </TabPane>

      <TabPane key="permission" tab="表单操作权限">
        <div class="pt-1">
          <FormPermissionPanel
            :items="knownExtList"
            :model-value="ext"
            :disabled="editor.disabled"
            @update:model-value="(value: Record<string, any>) => (ext = value)"
          />
        </div>
      </TabPane>

      <TabPane key="advanced" tab="高级设置">
        <div class="flex flex-col gap-4 pt-1">
          <FieldPermissionEditor
            v-model="fieldPermissions"
            :fields="formFieldOptions"
            :server-owned-fields="formServerOwnedFields"
            :disabled="editor.disabled"
          />
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">节点编码</span>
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
            <span class="text-muted-foreground text-xs">节点表单</span>
            <Select
              :value="formMode"
              :options="formModeOptions"
              :disabled="editor.disabled"
              @update:value="(value: any) => setFormMode(value)"
            />
            <Input
              v-if="formMode === 'business'"
              v-model:value="formPath"
              :disabled="editor.disabled"
              placeholder="业务表单路由，如 /workflow/leave"
            />
            <Select
              v-if="formMode === 'online'"
              v-model:value="formPath"
              :options="publishedFormOptions"
              :disabled="editor.disabled"
              show-search
              allow-clear
              placeholder="选择已发布的在线表单"
            />
            <span
              v-if="formMode === 'follow'"
              class="text-muted-foreground text-xs"
            >
              使用流程定义级表单绑定
            </span>
          </div>

          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">自定义权限标识</span>
            <div class="flex gap-2">
              <Input
                v-model:value="flagInput"
                size="small"
                :disabled="editor.disabled"
                placeholder="如 role:2 / dept:3 / ${initiator}"
                @press-enter="addFlag"
              />
              <Button size="small" :disabled="editor.disabled" @click="addFlag">
                添加
              </Button>
            </div>
            <span class="text-muted-foreground text-xs">
              支持用户
              id、role:、dept:、post:、manager、deptLeader、level:dept:1..3、${initiator}
              与 SpEL 表达式。
            </span>
          </div>

          <div
            v-if="nodeEventLabel"
            class="rounded border border-dashed px-2 py-1 text-xs opacity-70"
          >
            本节点已配置事件：{{ nodeEventLabel }}。事件配置需在流程 JSON
            中维护，设计器暂不提供编辑（保存不会丢弃该配置）。
          </div>

          <div class="flex flex-col gap-2">
            <span class="text-muted-foreground text-xs">监听器</span>
            <ListenerRows
              :rows="rows"
              :disabled="editor.disabled"
              :listeners="listeners"
            />
          </div>

          <div v-if="unknownExtList.length > 0" class="flex flex-col gap-2">
            <span class="text-muted-foreground text-xs">其他扩展属性</span>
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
        删除节点
      </Button>
      <span v-else />
      <Button type="primary" @click="emit('done')">完成</Button>
    </div>

    <SelectModal @finish="handleUserSelect" />

    <Modal
      v-model:open="levelOpen"
      title="逐级审批"
      ok-text="添加"
      cancel-text="取消"
      @ok="confirmLevel"
    >
      <div class="flex flex-col gap-3">
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">层级来源</span>
          <RadioGroup
            v-model:value="levelSource"
            option-type="button"
            button-style="solid"
            :options="[
              { label: '部门层级', value: 'dept' },
              { label: '汇报线', value: 'manager' },
            ]"
          />
        </div>
        <div class="flex items-center gap-2">
          <span class="text-muted-foreground text-xs">起始层级</span>
          <InputNumber v-model:value="levelStart" :min="1" :max="99" />
          <span class="text-muted-foreground text-xs">结束层级</span>
          <InputNumber
            v-model:value="levelEnd"
            :disabled="levelUnbounded"
            :min="levelStart"
            :max="99"
          />
          <Checkbox v-model:checked="levelUnbounded">直到最高层级</Checkbox>
        </div>
        <span class="text-muted-foreground text-xs">
          部门层级：发起人部门向上第 N 级负责人；汇报线：沿直属上级向上第 N 级。
        </span>
      </div>
    </Modal>
  </div>
</template>
