<script setup lang="ts">
import type { ChildNodeVo, ListenerVo } from '@/api/workflow/designer/model';
import type {
  ApprovalStep,
  AutomationAction,
  FieldPermissionRow,
  ListenerRow,
} from '@mud/workflow/core';

import { computed, nextTick, onMounted, ref, watch } from 'vue';

import {
  handlerFeedback,
  listenerList,
  nodeExt,
} from '@/api/workflow/designer';
import { useI18n } from '@mud/ui/locales';
import {
  buildFieldPermissionMap,
  extText,
  FIELD_PERMISSION_EXT_CODE,
  firstFieldError,
  formBindingSummary,
  initExtDefaults,
  joinListenerPath,
  joinListenerType,
  nodeKindLabel,
  parseFieldPermissions,
  parseListenerRows,
  permissionFlagLabel,
} from '@mud/workflow/core';
import { Alert, Button, Input, Modal, Select, Tag } from 'antdv-next';

import ListenerRows from '../../property/listener-rows.vue';
import NodeExtList from '../../property/node-ext-list.vue';
import PersonRuleMenu from '../components/PersonRuleMenu.vue';
import {
  findApprovalStep,
  useFlowEditor,
} from '../composables/use-flow-editor';
import AutomationActionEditor from './AutomationActionEditor.vue';
import FieldPermissionEditor from './FieldPermissionEditor.vue';

defineOptions({ name: 'NodeKindPanel' });

const emit = defineEmits<{ done: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const editor = useFlowEditor();
const selection = editor.selection;
const fieldDescriptors = computed(() => editor.fieldDescriptors.value);

const step = computed(() => {
  if (selection.value.type !== 'step') return null;
  return findApprovalStep(editor.document.value.steps, selection.value.id);
});

const stepId = computed(() => (step.value ? step.value.id : ''));
const kind = computed(() => step.value?.nodeKind ?? 'approval');
const title = computed(() => nodeKindLabel(kind.value));
const isPersonNode = computed(
  () => kind.value === 'cc' || kind.value === 'recipient',
);
const flags = computed(() => step.value?.permissionFlag ?? []);
const actions = computed<AutomationAction[]>(
  () => step.value?.automation ?? [],
);

const errors = computed(() =>
  editor.issues.value.filter(
    (issue) => issue.level === 'error' && issue.stepId === stepId.value,
  ),
);
const errorCount = computed(() => errors.value.length);
const nameError = computed(() =>
  firstFieldError(editor.issues.value, stepId.value, 'name'),
);
const permissionError = computed(() =>
  firstFieldError(editor.issues.value, stepId.value, 'permissionFlag'),
);
const formBindingError = computed(() =>
  firstFieldError(editor.issues.value, stepId.value, 'formBinding'),
);
const automationError = computed(() =>
  firstFieldError(editor.issues.value, stepId.value, 'automation'),
);
const automationRawError = computed(() => {
  if (
    kind.value !== 'automation' ||
    !step.value ||
    step.value.automation !== undefined
  )
    return '';
  const raw = step.value.ext?.AutomationEnum;
  if (raw === undefined) return '';
  return t('pages.workflow.mimic.nodeKindPanel.automationRawError', {
    raw: String(raw),
  });
});
const subProcessCodeError = computed(() =>
  firstFieldError(editor.issues.value, stepId.value, 'subProcessCode'),
);
const subProcessVersionError = computed(() =>
  firstFieldError(editor.issues.value, stepId.value, 'subProcessVersion'),
);
const subProcessInputError = computed(() =>
  firstFieldError(editor.issues.value, stepId.value, 'subProcessInput'),
);
const subProcessOutputError = computed(() =>
  firstFieldError(editor.issues.value, stepId.value, 'subProcessOutput'),
);

const name = computed({
  get: () => step.value?.name ?? '',
  set: (value: string) => commitStep((target) => (target.name = value)),
});

const codeDraft = ref('');
const listeners = ref<ListenerVo[]>([]);
const rows = ref<ListenerRow[]>([]);
const ext = ref<Record<string, any>>({});
const extList = ref<ChildNodeVo[]>([]);
const extListComponent = ref<null | { validate?: () => Promise<boolean> }>(
  null,
);
const fieldPermissions = ref<FieldPermissionRow[]>([]);
let initialized = false;

function patchExt(code: string, value: string) {
  const next = { ...ext.value };
  if (value) next[code] = value;
  else delete next[code];
  ext.value = next;
}

function subProcessField(code: string, fallback = '') {
  return computed({
    get: () => extText(ext.value, code) || fallback,
    set: (value: string) => patchExt(code, value.trim()),
  });
}

const subProcessCode = subProcessField('SubProcessCode');
const subProcessVersionPolicy = subProcessField(
  'SubProcessVersionPolicy',
  'latest',
);
const subProcessVersion = subProcessField('SubProcessVersion');
const subProcessInput = subProcessField('SubProcessInput');
const subProcessOutput = subProcessField('SubProcessOutput');

type FormMode = 'business' | 'follow' | 'none' | 'online';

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
    label: t('pages.workflow.mimic.nodeKindPanel.formFollow'),
    value: 'follow',
  },
  {
    label: t('pages.workflow.mimic.nodeKindPanel.formBusiness'),
    value: 'business',
  },
  {
    label: t('pages.workflow.mimic.nodeKindPanel.formOnline'),
    value: 'online',
    disabled: defaultOnlineBinding.value === null,
  },
  { label: t('pages.workflow.mimic.nodeKindPanel.formNone'), value: 'none' },
]);
const businessRoute = computed({
  get: () =>
    step.value?.formBinding?.kind === 'BUSINESS'
      ? step.value.formBinding.route
      : '',
  set: (value: string) =>
    commitStep((target) => {
      target.formBinding = { kind: 'BUSINESS', route: value.trim() };
    }),
});

function changeFormMode(value: unknown) {
  if (
    value === 'follow' ||
    value === 'none' ||
    value === 'business' ||
    value === 'online'
  ) {
    setFormMode(value);
  }
}

function setFormMode(mode: FormMode) {
  commitStep((target) => {
    if (mode === 'follow') {
      delete target.formBinding;
      return;
    }
    if (mode === 'none') {
      target.formBinding = null;
      return;
    }
    if (mode === 'online') {
      const binding = editor.document.value.formBinding;
      if (binding?.kind === 'ONLINE') target.formBinding = { ...binding };
      return;
    }
    const current = target.formBinding;
    target.formBinding = {
      kind: 'BUSINESS',
      route: current?.kind === 'BUSINESS' ? current.route : '',
    };
  });
}

const VERSION_POLICY_OPTIONS: { labelKey: string; value: string }[] = [
  {
    labelKey: 'pages.workflow.mimic.nodeKindPanel.versionLatest',
    value: 'latest',
  },
  {
    labelKey: 'pages.workflow.mimic.nodeKindPanel.versionFixed',
    value: 'fixed',
  },
];

function changeVersionPolicy(value: unknown) {
  const policy = String(value ?? '');
  if (policy !== 'latest' && policy !== 'fixed') return;
  patchExt('SubProcessVersionPolicy', policy);
  if (policy !== 'fixed') patchExt('SubProcessVersion', '');
}

function commitStep(mutator: (target: ApprovalStep) => void) {
  const id = stepId.value;
  editor.commit((draft) => {
    const target = findApprovalStep(draft.steps, id);
    if (target) mutator(target);
  });
}

function addRuleFlag(flag: string) {
  commitStep((target) => {
    if (!target.permissionFlag.includes(flag)) {
      target.permissionFlag.push(flag);
    }
  });
}

function removeFlag(index: number) {
  commitStep((target) => target.permissionFlag.splice(index, 1));
}

function openSelect(tab?: string) {
  editor.openHandlerPicker?.(stepId.value, tab);
}

function updateActions(next: AutomationAction[]) {
  commitStep((target) => {
    target.automation = next;
  });
}

function addAction() {
  updateActions([...actions.value, { key: '', type: 'variable', value: '' }]);
}

function removeAction(index: number) {
  updateActions(actions.value.filter((_item, i) => i !== index));
}

function moveAction(index: number, offset: number) {
  const target = index + offset;
  if (target < 0 || target >= actions.value.length) return;
  const next = [...actions.value];
  const [item] = next.splice(index, 1);
  if (item) next.splice(target, 0, item);
  updateActions(next);
}

function patchAction(index: number, patch: Record<string, any>) {
  const next = JSON.parse(JSON.stringify(actions.value)) as AutomationAction[];
  next[index] = { ...(next[index] ?? {}), ...patch } as AutomationAction;
  updateActions(next);
}

function handleCodeBlur() {
  const current = step.value?.id ?? '';
  const value = codeDraft.value.trim();
  if (!value || value === current) {
    codeDraft.value = current;
    return;
  }
  Modal.confirm({
    title: t('pages.workflow.mimic.nodeKindPanel.codeTitle'),
    content: t('pages.workflow.mimic.nodeKindPanel.codeContent'),
    okText: t('pages.workflow.mimic.nodeKindPanel.modify'),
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
    title: t('pages.workflow.mimic.nodeKindPanel.deleteTitle', {
      title: title.value,
    }),
    content: t('pages.workflow.mimic.nodeKindPanel.deleteContent', {
      name:
        step.value.name || t('pages.workflow.mimic.nodeKindPanel.unnamedNode'),
    }),
    okText: t('pages.common.delete'),
    okType: 'danger',
    cancelText: t('pages.common.cancel'),
    onOk: () => editor.remove(step.value!.id),
  });
}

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
      { historyKey: `node.listener.${id}` },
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
        // 字段权限由独立编辑器维护，避免被扩展属性保存覆盖
        const fieldPermission = target.ext?.[FIELD_PERMISSION_EXT_CODE];
        if (fieldPermission === undefined) {
          delete next[FIELD_PERMISSION_EXT_CODE];
        } else {
          next[FIELD_PERMISSION_EXT_CODE] = fieldPermission;
        }
        target.ext = next;
      },
      { historyKey: `node.ext.${id}` },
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
      { historyKey: `node.fieldPermission.${id}` },
    );
  },
  { deep: true },
);

async function syncStep() {
  const current = step.value;
  if (!current) return;
  initialized = false;
  codeDraft.value = current.id;
  rows.value = parseListenerRows(current.listenerType, current.listenerPath);
  if (rows.value.length === 0) rows.value = [{}];
  ext.value = initExtDefaults({ ...(current.ext ?? {}) }, extList.value);
  delete ext.value[FIELD_PERMISSION_EXT_CODE];
  fieldPermissions.value = parseFieldPermissions(
    current.ext?.[FIELD_PERMISSION_EXT_CODE],
  );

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
  void syncStep();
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
  await syncStep();
});

async function validate(): Promise<boolean> {
  return (await extListComponent.value?.validate?.()) ?? true;
}

defineExpose({ validate });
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
        :placeholder="$t('pages.workflow.mimic.nodeKindPanel.nodeName')"
      />
      <Tag v-if="errorCount > 0" color="red" class="!m-0 shrink-0">
        {{
          $t('pages.workflow.mimic.nodeKindPanel.issueCount', {
            count: errorCount,
          })
        }}
      </Tag>
    </div>
    <span v-if="nameError" class="text-xs text-red-500">{{ nameError }}</span>

    <div class="mt-3 flex min-h-0 flex-1 flex-col gap-4 overflow-y-auto">
      <template v-if="isPersonNode">
        <div class="flex flex-col gap-2">
          <span class="text-muted-foreground text-xs">{{ title }}</span>
          <span
            v-if="kind === 'recipient'"
            class="text-muted-foreground text-xs"
          >
            {{ $t('pages.workflow.mimic.nodeKindPanel.recipientHint') }}
          </span>
          <PersonRuleMenu
            :disabled="editor.disabled"
            :field-descriptors="fieldDescriptors"
            :selected="flags"
            @add="addRuleFlag"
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
              {{
                kind === 'cc'
                  ? $t('pages.workflow.mimic.nodeKindPanel.noCc')
                  : $t('pages.workflow.mimic.nodeKindPanel.noRecipient')
              }}
            </span>
          </div>
          <div v-if="!editor.disabled">
            <Button size="small" type="primary" @click="openSelect()">
              {{
                kind === 'cc'
                  ? $t('pages.workflow.mimic.nodeKindPanel.addCc')
                  : $t('pages.workflow.mimic.nodeKindPanel.addRecipient')
              }}
            </Button>
          </div>
          <span v-if="permissionError" class="text-xs text-red-500">
            {{ permissionError }}
          </span>
        </div>
      </template>

      <template v-if="kind === 'subProcess'">
        <div class="flex flex-col gap-2">
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.workflow.mimic.nodeKindPanel.subProcessHint') }}
          </span>
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">{{
              $t('pages.workflow.mimic.nodeKindPanel.subProcessCode')
            }}</span>
            <Input
              v-model:value="subProcessCode"
              size="small"
              :placeholder="
                $t(
                  'pages.workflow.mimic.nodeKindPanel.subProcessCodePlaceholder',
                )
              "
              :disabled="editor.disabled"
              :status="subProcessCodeError ? 'error' : undefined"
            />
            <span v-if="subProcessCodeError" class="text-xs text-red-500">
              {{ subProcessCodeError }}
            </span>
          </div>
          <div class="grid grid-cols-2 gap-2">
            <div class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">{{
                $t('pages.workflow.mimic.nodeKindPanel.versionPolicy')
              }}</span>
              <Select
                :value="subProcessVersionPolicy"
                size="small"
                :options="
                  VERSION_POLICY_OPTIONS.map((item) => ({
                    label: $t(item.labelKey),
                    value: item.value,
                  }))
                "
                :disabled="editor.disabled"
                @change="changeVersionPolicy"
              />
            </div>
            <div
              v-if="subProcessVersionPolicy === 'fixed'"
              class="flex flex-col gap-1"
            >
              <span class="text-muted-foreground text-xs">{{
                $t('pages.workflow.mimic.nodeKindPanel.version')
              }}</span>
              <Input
                v-model:value="subProcessVersion"
                size="small"
                :placeholder="
                  $t('pages.workflow.mimic.nodeKindPanel.versionPlaceholder')
                "
                :disabled="editor.disabled"
                :status="subProcessVersionError ? 'error' : undefined"
              />
              <span v-if="subProcessVersionError" class="text-xs text-red-500">
                {{ subProcessVersionError }}
              </span>
            </div>
          </div>
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">
              {{ $t('pages.workflow.mimic.nodeKindPanel.inputMapping') }}
            </span>
            <Input
              v-model:value="subProcessInput"
              size="small"
              placeholder="childDays=leaveDays"
              :disabled="editor.disabled"
              :status="subProcessInputError ? 'error' : undefined"
            />
            <span v-if="subProcessInputError" class="text-xs text-red-500">
              {{ subProcessInputError }}
            </span>
          </div>
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">
              {{ $t('pages.workflow.mimic.nodeKindPanel.outputMapping') }}
            </span>
            <Input
              v-model:value="subProcessOutput"
              size="small"
              placeholder="leaveResult=childResult"
              :disabled="editor.disabled"
              :status="subProcessOutputError ? 'error' : undefined"
            />
            <span v-if="subProcessOutputError" class="text-xs text-red-500">
              {{ subProcessOutputError }}
            </span>
          </div>
        </div>
      </template>

      <template v-if="kind === 'automation'">
        <div class="flex items-center justify-between">
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.workflow.mimic.nodeKindPanel.automationHint') }}
          </span>
          <Button v-if="!editor.disabled" size="small" @click="addAction">
            {{ $t('pages.workflow.mimic.nodeKindPanel.addAction') }}
          </Button>
        </div>
        <Alert
          v-if="automationRawError"
          type="warning"
          show-icon
          :message="automationRawError"
        />
        <span
          v-if="actions.length === 0 && !automationRawError"
          class="text-xs text-red-500"
        >
          {{ $t('pages.workflow.mimic.nodeKindPanel.noAction') }}
        </span>
        <span v-if="automationError" class="text-xs text-red-500">
          {{ automationError }}
        </span>
        <AutomationActionEditor
          v-for="(action, index) in actions"
          :key="index"
          :action="action"
          :index="index"
          :total="actions.length"
          :disabled="editor.disabled"
          @patch="(patch) => patchAction(index, patch)"
          @move="(offset) => moveAction(index, offset)"
          @remove="removeAction(index)"
        />
      </template>

      <div class="border-border flex flex-col gap-2 border-t pt-3">
        <span class="text-muted-foreground text-xs">{{
          $t('pages.workflow.mimic.nodeKindPanel.advanced')
        }}</span>
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.nodeKindPanel.nodeCode')
          }}</span>
          <Input
            v-model:value="codeDraft"
            size="small"
            :disabled="editor.disabled"
            @blur="handleCodeBlur"
          />
        </div>
        <div v-if="kind !== 'subProcess'" class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.nodeKindPanel.nodeForm')
          }}</span>
          <Select
            :value="formMode"
            size="small"
            :options="formModeOptions"
            :disabled="editor.disabled"
            @update:value="changeFormMode"
          />
          <Input
            v-if="formMode === 'business'"
            v-model:value="businessRoute"
            size="small"
            :placeholder="
              $t('pages.workflow.mimic.nodeKindPanel.businessRoutePlaceholder')
            "
            :disabled="editor.disabled"
            :status="formBindingError ? 'error' : undefined"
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
            {{ $t('pages.workflow.mimic.nodeKindPanel.followHint') }}
          </span>
          <span
            v-if="formMode === 'none'"
            class="text-muted-foreground text-xs"
          >
            {{ $t('pages.workflow.mimic.nodeKindPanel.noneHint') }}
          </span>
          <span v-if="formBindingError" class="text-xs text-red-500">
            {{ formBindingError }}
          </span>
        </div>
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.nodeKindPanel.listener')
          }}</span>
          <ListenerRows
            :rows="rows"
            :disabled="editor.disabled"
            :listeners="listeners"
          />
        </div>
        <div v-if="extList.length > 0" class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.nodeKindPanel.ext')
          }}</span>
          <NodeExtList
            ref="extListComponent"
            :model-value="ext"
            :disabled="editor.disabled"
            :form-list="
              extList.filter((item) => item.code !== 'FormFieldPermissionEnum')
            "
          />
        </div>
        <div v-if="kind === 'recipient'" class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.nodeKindPanel.fieldPermission')
          }}</span>
          <FieldPermissionEditor
            v-model="fieldPermissions"
            :field-descriptors="fieldDescriptors"
            :disabled="editor.disabled"
          />
        </div>
      </div>
    </div>

    <div
      class="border-border mt-3 flex shrink-0 items-center justify-between border-t pt-3"
    >
      <Button
        danger
        size="small"
        :disabled="editor.disabled"
        @click="handleRemove"
      >
        {{ $t('pages.workflow.mimic.nodeKindPanel.deleteNode') }}
      </Button>
      <Button size="small" type="primary" @click="emit('done')">{{
        $t('pages.workflow.mimic.nodeKindPanel.done')
      }}</Button>
    </div>
  </div>
</template>
