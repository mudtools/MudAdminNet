<script setup lang="ts">
import type { ChildNodeVo, ListenerVo } from '@/api/workflow/designer/model';

import type { ListenerRow } from '../../property/property-format';
import type {
  ApprovalStep,
  AutomationAction,
  FieldPermissionRow,
} from '../model/types';

import { computed, nextTick, onMounted, ref, watch } from 'vue';

import {
  handlerFeedback,
  listenerList,
  nodeExt,
} from '@/api/workflow/designer';
import {
  Button,
  Input,
  Modal,
  Select,
  Tag,
  TextArea,
} from 'antdv-next';

import ListenerRows from '../../property/listener-rows.vue';
import NodeExtList from '../../property/node-ext-list.vue';
import {
  initExtDefaults,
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
import { nodeKindLabel, permissionFlagLabel } from '../model/summary';
import FieldPermissionEditor from './FieldPermissionEditor.vue';

defineOptions({ name: 'NodeKindPanel' });

const emit = defineEmits<{ done: [] }>();

const editor = useFlowEditor();
const selection = editor.selection;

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
const actions = computed<AutomationAction[]>(() => step.value?.automation ?? []);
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

const name = computed({
  get: () => step.value?.name ?? '',
  set: (value: string) => commitStep((target) => (target.name = value)),
});

const formPath = computed({
  get: () => step.value?.formPath ?? '',
  set: (value: string) => commitStep((target) => (target.formPath = value)),
});

const codeDraft = ref('');
const listeners = ref<ListenerVo[]>([]);
const rows = ref<ListenerRow[]>([]);
const ext = ref<Record<string, any>>({});
const extList = ref<ChildNodeVo[]>([]);
const fieldPermissions = ref<FieldPermissionRow[]>([]);
let initialized = false;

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

function setHeader(actionIndex: number, headerIndex: number, key: string, value: string) {
  const action = actions.value[actionIndex];
  if (!action || action.type !== 'http') return;
  const entries = Object.entries(action.headers ?? {});
  entries[headerIndex] = [key, value];
  patchAction(actionIndex, {
    headers: Object.fromEntries(entries.filter(([k]) => k.trim())),
  });
}

function addHeader(actionIndex: number) {
  const action = actions.value[actionIndex];
  if (!action || action.type !== 'http') return;
  patchAction(actionIndex, { headers: { ...(action.headers ?? {}), '': '' } });
}

function removeHeader(actionIndex: number, headerIndex: number) {
  const action = actions.value[actionIndex];
  if (!action || action.type !== 'http') return;
  const entries = Object.entries(action.headers ?? {}).filter(
    (_item, i) => i !== headerIndex,
  );
  patchAction(actionIndex, { headers: Object.fromEntries(entries) });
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
    title: `删除${title.value}`,
    content: `确认删除「${step.value.name || '未命名节点'}」？删除后可通过撤销恢复。`,
    okText: '删除',
    okType: 'danger',
    cancelText: '取消',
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

    <div class="mt-3 flex min-h-0 flex-1 flex-col gap-4 overflow-y-auto">
      <template v-if="isPersonNode">
        <div class="flex flex-col gap-2">
          <span class="text-muted-foreground text-xs">{{ title }}</span>
          <span v-if="kind === 'recipient'" class="text-muted-foreground text-xs">
            办理人只填写表单，不能通过或退回；提交后流程继续。
          </span>
          <PersonRuleMenu
            :disabled="editor.disabled"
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
              请至少设置一名{{ kind === 'cc' ? '抄送人' : '办理人' }}
            </span>
          </div>
          <div v-if="!editor.disabled">
            <Button size="small" type="primary" @click="openSelect()">
              添加{{ kind === 'cc' ? '抄送人' : '办理人' }}
            </Button>
          </div>
          <span v-if="permissionError" class="text-xs text-red-500">
            {{ permissionError }}
          </span>
        </div>
      </template>

      <template v-else-if="kind === 'automation'">
        <div class="flex items-center justify-between">
          <span class="text-muted-foreground text-xs">
            命中该节点时按顺序执行，成功后自动继续
          </span>
          <Button v-if="!editor.disabled" size="small" @click="addAction">
            添加动作
          </Button>
        </div>
        <span v-if="actions.length === 0" class="text-xs text-red-500">
          至少配置一个自动化动作
        </span>
        <div
          v-for="(action, index) in actions"
          :key="index"
          class="border-border flex flex-col gap-2 rounded-md border p-2"
        >
          <div class="flex items-center gap-2">
            <Select
              :value="action.type"
              size="small"
              class="w-28"
              :disabled="editor.disabled"
              :options="[
                { label: 'HTTP 连接器', value: 'http' },
                { label: '设置变量', value: 'variable' },
                { label: '发送消息', value: 'message' },
              ]"
              @update:value="
                (value: any) =>
                  patchAction(
                    index,
                    value === 'http'
                      ? { body: '', method: 'POST', type: value, url: '' }
                      : value === 'variable'
                        ? { key: '', type: value, value: '' }
                        : { content: '', type: value, userIds: '' },
                  )
              "
            />
            <div class="flex-1" />
            <Button
              size="small"
              type="text"
              :disabled="editor.disabled || index === 0"
              @click="moveAction(index, -1)"
            >
              上移
            </Button>
            <Button
              size="small"
              type="text"
              :disabled="editor.disabled || index === actions.length - 1"
              @click="moveAction(index, 1)"
            >
              下移
            </Button>
            <Button
              size="small"
              type="text"
              danger
              :disabled="editor.disabled"
              @click="removeAction(index)"
            >
              删除
            </Button>
          </div>

          <template v-if="action.type === 'http'">
            <div class="flex gap-2">
              <Select
                :value="action.method"
                size="small"
                class="w-24"
                :disabled="editor.disabled"
                :options="['GET', 'POST', 'PUT', 'DELETE'].map((value) => ({ label: value, value }))"
                @update:value="(value: any) => patchAction(index, { method: value })"
              />
              <Input
                :value="action.url"
                size="small"
                placeholder="https://example.com/hook"
                :disabled="editor.disabled"
                @update:value="(value: string) => patchAction(index, { url: value })"
              />
            </div>
            <div class="flex flex-col gap-1">
              <div class="flex items-center justify-between">
                <span class="text-muted-foreground text-xs">请求头</span>
                <Button
                  v-if="!editor.disabled"
                  size="small"
                  type="link"
                  @click="addHeader(index)"
                >
                  添加请求头
                </Button>
              </div>
              <div
                v-for="(header, headerIndex) in Object.entries(action.headers ?? {})"
                :key="headerIndex"
                class="flex gap-2"
              >
                <Input
                  :value="header[0]"
                  size="small"
                  placeholder="Header"
                  :disabled="editor.disabled"
                  @update:value="(next: string) => setHeader(index, headerIndex, next, header[1])"
                />
                <Input
                  :value="header[1]"
                  size="small"
                  placeholder="值"
                  :disabled="editor.disabled"
                  @update:value="(next: string) => setHeader(index, headerIndex, header[0], next)"
                />
                <Button
                  v-if="!editor.disabled"
                  size="small"
                  type="text"
                  danger
                  @click="removeHeader(index, headerIndex)"
                >
                  删除
                </Button>
              </div>
            </div>
            <TextArea
              :value="action.body"
              :rows="2"
              placeholder="请求体（支持 ${变量名}）"
              :disabled="editor.disabled"
              @update:value="(value?: string | number) => patchAction(index, { body: String(value ?? '') })"
            />
          </template>

          <template v-else-if="action.type === 'variable'">
            <div class="flex gap-2">
              <Input
                :value="action.key"
                size="small"
                placeholder="变量名，如 auditResult"
                :disabled="editor.disabled"
                @update:value="(value: string) => patchAction(index, { key: value })"
              />
              <Input
                :value="action.value"
                size="small"
                placeholder="变量值"
                :disabled="editor.disabled"
                @update:value="(value: string) => patchAction(index, { value })"
              />
            </div>
          </template>

          <template v-else>
            <Input
              :value="action.userIds"
              size="small"
              placeholder="接收人 id，逗号分隔"
              :disabled="editor.disabled"
              @update:value="(value: string) => patchAction(index, { userIds: value })"
            />
            <TextArea
              :value="action.content"
              :rows="2"
              placeholder="消息内容"
              :disabled="editor.disabled"
              @update:value="(value?: string | number) => patchAction(index, { content: String(value ?? '') })"
            />
          </template>
        </div>
      </template>

      <div class="border-border flex flex-col gap-2 border-t pt-3">
        <span class="text-muted-foreground text-xs">高级设置</span>
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">节点编码</span>
          <Input
            v-model:value="codeDraft"
            size="small"
            :disabled="editor.disabled"
            @blur="handleCodeBlur"
          />
        </div>
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">表单路径</span>
          <Input
            v-model:value="formPath"
            size="small"
            placeholder="/workflow/form/xxx"
            :disabled="editor.disabled"
          />
        </div>
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">监听器</span>
          <ListenerRows
            :rows="rows"
            :disabled="editor.disabled"
            :listeners="listeners"
          />
        </div>
        <div v-if="extList.length > 0" class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">扩展属性</span>
          <NodeExtList
            :model-value="ext"
            :disabled="editor.disabled"
            :form-list="extList.filter((item) => item.code !== 'FormFieldPermissionEnum')"
          />
        </div>
        <div v-if="kind === 'recipient'" class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">字段级表单权限</span>
          <FieldPermissionEditor
            v-model="fieldPermissions"
            :disabled="editor.disabled"
          />
        </div>
      </div>
    </div>

    <div class="border-border mt-3 flex shrink-0 items-center justify-between border-t pt-3">
      <Button danger size="small" :disabled="editor.disabled" @click="handleRemove">
        删除节点
      </Button>
      <Button size="small" type="primary" @click="emit('done')">完成</Button>
    </div>
  </div>
</template>
