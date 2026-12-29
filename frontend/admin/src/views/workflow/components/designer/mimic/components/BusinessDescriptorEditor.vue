<script setup lang="ts">
import type {
  WorkflowBusinessFormDescriptorInput,
  WorkflowBusinessFormFieldDescriptor,
} from '@mud/contracts/workflow';

import { computed, ref, watch } from 'vue';

import { workflowDefinitionList } from '@/api/workflow/definition';
import { queryDefById } from '@/api/workflow/designer';
import { useI18n } from '@mud/ui/locales';
import {
  createBusinessFormDescriptorExample,
  findBusinessFormManifest,
  parseStoredBusinessDescriptor,
  validateBusinessFormDescriptorInput,
} from '@mud/workflow/core';
import {
  Alert,
  Button,
  Checkbox,
  Input,
  Modal,
  Select,
  Tag,
  TextArea,
} from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';
import {
  applyConditionableFlag,
  applyServerOwnedFlag,
  CONTROL_TYPE_OPTIONS,
  createFieldDescriptor,
  operatorOptions,
  rederiveFieldDescriptor,
  serializeFieldsInput,
} from './business-descriptor-fields';

defineOptions({ name: 'BusinessDescriptorEditor' });

const props = defineProps<{ disabled?: boolean }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const editor = useFlowEditor();
const fileInput = ref<HTMLInputElement>();
const document = editor.document;
const binding = computed(() => document.value.formBinding);
const route = computed(() =>
  binding.value?.kind === 'BUSINESS' ? binding.value.route : '',
);
const routeRegistered = computed(() =>
  Boolean(findBusinessFormManifest(route.value)),
);

const fields = ref<WorkflowBusinessFormFieldDescriptor[]>([]);
const jsonText = ref('');
const jsonError = ref('');
/** 右侧 JSON 是否被手工改过（未应用前以文本为准提交） */
const jsonDirty = ref(false);

const importOpen = ref(false);
const importing = ref(false);
const importId = ref('');
const importList = ref<{ label: string; value: string }[]>([]);
const importError = ref('');
/** JSON 全屏编辑：同一份 jsonText，长内容不再受面板高度挤压 */
const jsonFullscreen = ref(false);

function cloneFields(
  source: readonly WorkflowBusinessFormFieldDescriptor[],
): WorkflowBusinessFormFieldDescriptor[] {
  return source.map((field) => ({
    ...field,
    allowedOperators: [...field.allowedOperators],
    ...(field.options
      ? { options: field.options.map((item) => ({ ...item })) }
      : {}),
  }));
}

/**
 * 载入开始节点存储快照的字段。
 * 不以绑定 route 预筛：仅改 route 不应清空已声明字段（字段内容与 route 无关）；
 * 读回 route 与绑定不一致由文档级校验报错，保存时按当前绑定重新注入。
 */
function loadStored(): void {
  const raw = document.value.startExt?.BusinessFormDescriptor;
  if (raw === undefined || raw === null || raw === '') {
    // 无快照：保留当前编辑态，仅补齐空模板便于直接编辑。
    if (fields.value.length === 0 && !jsonText.value) {
      jsonText.value = serializeFieldsInput([]);
    }
    return;
  }
  const parsed = parseStoredBusinessDescriptor(raw);
  if (!parsed.descriptor) return;
  fields.value = cloneFields(parsed.descriptor.fields);
  syncJsonFromFields();
}

function syncJsonFromFields(): void {
  jsonText.value = serializeFieldsInput(fields.value);
  jsonDirty.value = false;
  jsonError.value = '';
}

// 只跟随快照内容变化：提交后回写、撤销/重做、草稿恢复；route 变化不重载。
watch(() => document.value.startExt?.BusinessFormDescriptor, loadStored, {
  immediate: true,
});

function onJsonInput(value: number | string | undefined): void {
  jsonText.value = String(value ?? '');
  jsonDirty.value = true;
  jsonError.value = '';
}

function addField(): void {
  if (props.disabled) return;
  let index = fields.value.length + 1;
  let field = `field${index}`;
  while (fields.value.some((item) => item.field === field)) {
    index += 1;
    field = `field${index}`;
  }
  fields.value.push(
    createFieldDescriptor(
      field,
      t('pages.workflow.mimic.businessDescriptor.newFieldTitle', { index }),
    ),
  );
  syncJsonFromFields();
}

function removeField(index: number): void {
  if (props.disabled) return;
  fields.value.splice(index, 1);
  syncJsonFromFields();
}

function moveField(index: number, delta: number): void {
  if (props.disabled) return;
  const target = index + delta;
  if (target < 0 || target >= fields.value.length) return;
  const item = fields.value[index];
  if (!item) return;
  fields.value.splice(index, 1);
  fields.value.splice(target, 0, item);
  syncJsonFromFields();
}

function updateField(
  index: number,
  patch: Partial<WorkflowBusinessFormFieldDescriptor>,
): void {
  if (props.disabled) return;
  const current = fields.value[index];
  if (!current) return;
  Object.assign(current, patch);
  syncJsonFromFields();
}

function changeControlType(index: number, controlType: unknown): void {
  if (props.disabled || typeof controlType !== 'string') return;
  const current = fields.value[index];
  if (!current) return;
  fields.value[index] = rederiveFieldDescriptor(current, controlType);
  syncJsonFromFields();
}

function toggleServerOwned(index: number, serverOwned: boolean): void {
  if (props.disabled) return;
  const current = fields.value[index];
  if (!current) return;
  fields.value[index] = applyServerOwnedFlag(
    current,
    serverOwned,
    t('pages.workflow.mimic.businessDescriptor.serverOwnedReason'),
  );
  syncJsonFromFields();
}

function toggleConditionable(index: number, conditionable: boolean): void {
  if (props.disabled) return;
  const current = fields.value[index];
  if (!current) return;
  fields.value[index] = applyConditionableFlag(current, conditionable);
  syncJsonFromFields();
}

function fillExample(): void {
  if (props.disabled) return;
  fields.value = cloneFields(createBusinessFormDescriptorExample().fields);
  syncJsonFromFields();
}

async function copyJson(): Promise<void> {
  try {
    await navigator.clipboard.writeText(jsonText.value);
    editor.notify?.(t('pages.workflow.mimic.businessDescriptor.copied'));
  } catch {
    // 剪贴板不可用时保持静默，JSON 仍可直接选中复制。
  }
}

/** 从本地文件导入输入态 JSON：读入后进入编辑态，由「校验并应用」写回快照。 */
function importJsonFile(): void {
  if (props.disabled) return;
  fileInput.value?.click();
}

async function onJsonFileSelected(event: Event): Promise<void> {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = '';
  if (!file) return;
  try {
    jsonText.value = await file.text();
    jsonDirty.value = true;
  } catch {
    editor.notify?.(
      t('pages.workflow.mimic.businessDescriptor.importJsonFailed'),
    );
  }
}

async function openImport(): Promise<void> {
  if (props.disabled) return;
  importOpen.value = true;
  importError.value = '';
  importId.value = '';
  importList.value = [];
  try {
    const page = await workflowDefinitionList({ pageNum: 1, pageSize: 50 });
    importList.value = (page.rows ?? [])
      .map((row) => ({ label: row.flowName || row.flowCode, value: row.id }))
      .filter((item) => Boolean(item.value));
  } catch (error) {
    importError.value = error instanceof Error ? error.message : String(error);
  }
}

/**
 * 从原始 DefJson 中读取开始节点 ext 里的 BusinessFormDescriptor 存储快照。
 * 导入只需字段元数据，不依赖完整流程结构能否解析。
 */
function readStartDescriptor(def: unknown): unknown {
  const nodeList = (
    def as { nodeList?: { ext?: unknown; nodeType?: number }[] }
  )?.nodeList;
  const start = (nodeList ?? []).find((node) => node.nodeType === 0);
  if (!start?.ext) return undefined;
  try {
    const list = JSON.parse(String(start.ext)) as {
      code?: string;
      value?: unknown;
    }[];
    const item = Array.isArray(list)
      ? list.find((entry) => entry.code === 'BusinessFormDescriptor')
      : null;
    return item?.value;
  } catch {
    return undefined;
  }
}

async function confirmImport(): Promise<void> {
  if (!importId.value) return;
  importing.value = true;
  importError.value = '';
  try {
    const info = await queryDefById(importId.value);
    const infoBinding = (
      info as { formBinding?: { kind?: string; route?: string } }
    ).formBinding;
    const parsed = parseStoredBusinessDescriptor(
      readStartDescriptor(info),
      infoBinding?.kind === 'BUSINESS' ? infoBinding.route : undefined,
    );
    if (!parsed.descriptor) {
      importError.value =
        parsed.error ??
        t('pages.workflow.mimic.businessDescriptor.importNoDescriptor');
      return;
    }
    fields.value = cloneFields(parsed.descriptor.fields);
    syncJsonFromFields();
    importOpen.value = false;
  } catch (error) {
    importError.value = error instanceof Error ? error.message : String(error);
  } finally {
    importing.value = false;
  }
}

/** 纯校验：不写快照、不产生副作用（供设计器保存/发布前调用）。 */
function validateInput(): string[] {
  return collectInput().errors;
}

/**
 * 汇总待提交的编辑态输入（无 route）；JSON 脏时以文本为准解析。
 * 通过时返回规范化字段集，供提交与校验共用同一口径。
 */
function collectInput(): {
  errors: string[];
  fields?: WorkflowBusinessFormFieldDescriptor[];
} {
  if (binding.value?.kind !== 'BUSINESS') return { errors: [] };

  let next = fields.value;
  if (jsonDirty.value) {
    let raw: unknown;
    try {
      raw = JSON.parse(jsonText.value);
    } catch (error) {
      const message = t(
        'pages.workflow.mimic.businessDescriptor.invalidJsonDetail',
        { detail: error instanceof Error ? error.message : '' },
      );
      jsonError.value = message;
      return { errors: [message] };
    }
    // 先按原始文本校验：粘贴含 route 的存储态快照会在此被拒绝，route 唯一真源是绑定。
    const error = validateBusinessFormDescriptorInput(raw);
    if (error) {
      jsonError.value = error;
      return { errors: [error] };
    }
    const parsed = raw as WorkflowBusinessFormDescriptorInput;
    next = cloneFields(parsed.fields ?? []);
  }

  const input: WorkflowBusinessFormDescriptorInput = {
    schemaVersion: 1,
    engine: 'business-descriptor',
    fields: next.map((field) => ({ ...field })),
  };
  const error = validateBusinessFormDescriptorInput(input);
  if (error) {
    jsonError.value = error;
    return { errors: [error] };
  }
  return { errors: [], fields: next };
}

/** 校验并应用：编辑态只持输入（无 route），通过后写入存储态并注入当前绑定 route。 */
function submit(): string[] {
  const result = collectInput();
  if (result.errors.length > 0) return result.errors;
  const currentBinding = binding.value;
  if (currentBinding?.kind !== 'BUSINESS' || !result.fields) return [];

  fields.value = cloneFields(result.fields);
  syncJsonFromFields();
  editor.commit((draft) => {
    draft.startExt = {
      ...draft.startExt,
      BusinessFormDescriptor: {
        schemaVersion: 1,
        engine: 'business-descriptor',
        fields: result.fields!.map((field) => ({ ...field })),
        route: currentBinding.route,
      },
    };
  });
  return [];
}

function hasUserContent(): boolean {
  return fields.value.length > 0;
}

// flush 与 submit 同义：保存前把编辑态校验并写入文档，返回校验错误。
defineExpose({
  flush: submit,
  hasUserContent,
  submit,
  validate: validateInput,
});
</script>

<template>
  <div class="flex flex-col gap-3">
    <div class="flex flex-wrap items-center justify-between gap-2">
      <span class="text-muted-foreground text-xs">
        {{
          t('pages.workflow.mimic.businessDescriptor.routeLabel', {
            value: route || '-',
          })
        }}
        <Tag
          v-if="route"
          class="ml-2"
          :color="routeRegistered ? 'green' : 'orange'"
        >
          {{
            routeRegistered
              ? t('pages.workflow.mimic.businessDescriptor.registered')
              : t('pages.workflow.mimic.businessDescriptor.unregistered')
          }}
        </Tag>
      </span>
      <div class="flex flex-wrap gap-2">
        <Button size="small" :disabled="disabled" @click="addField">
          {{ t('pages.workflow.mimic.businessDescriptor.addField') }}
        </Button>
        <Button size="small" :disabled="disabled" @click="fillExample">
          {{ t('pages.workflow.mimic.businessDescriptor.fillExample') }}
        </Button>
        <Button size="small" :disabled="disabled" @click="importJsonFile">
          {{ t('pages.workflow.mimic.businessDescriptor.importJsonFile') }}
        </Button>
        <input
          ref="fileInput"
          type="file"
          accept="application/json,.json"
          class="hidden"
          @change="onJsonFileSelected"
        />
        <Button size="small" :disabled="disabled" @click="openImport">
          {{ t('pages.workflow.mimic.businessDescriptor.importFromProcess') }}
        </Button>
        <Button size="small" @click="copyJson">
          {{ t('pages.workflow.mimic.businessDescriptor.copyJson') }}
        </Button>
        <Button
          size="small"
          :disabled="disabled"
          @click="jsonFullscreen = true"
        >
          {{ t('pages.workflow.mimic.businessDescriptor.fullscreenEdit') }}
        </Button>
      </div>
    </div>

    <Alert
      v-if="!routeRegistered"
      type="warning"
      show-icon
      :message="
        t('pages.workflow.mimic.businessDescriptor.unregisteredWarning')
      "
    />

    <div class="grid gap-4 lg:grid-cols-2">
      <div class="flex flex-col gap-2">
        <div
          class="text-muted-foreground grid grid-cols-12 gap-2 px-1 text-xs font-medium"
        >
          <span class="col-span-3">{{
            t('pages.workflow.mimic.businessDescriptor.columnField')
          }}</span>
          <span class="col-span-3">{{
            t('pages.workflow.mimic.businessDescriptor.columnTitle')
          }}</span>
          <span class="col-span-3">{{
            t('pages.workflow.mimic.businessDescriptor.columnControl')
          }}</span>
          <span class="col-span-3">{{
            t('pages.workflow.mimic.businessDescriptor.columnFlags')
          }}</span>
        </div>

        <p
          v-if="fields.length === 0"
          class="text-muted-foreground rounded-md border border-dashed px-3 py-6 text-center text-xs"
        >
          {{ t('pages.workflow.mimic.businessDescriptor.emptyFields') }}
        </p>

        <div
          v-for="(field, index) in fields"
          :key="`${field.field}-${index}`"
          class="rounded-md border px-2 py-2"
        >
          <div class="grid grid-cols-12 items-center gap-2">
            <Input
              class="col-span-3"
              size="small"
              :value="field.field"
              :disabled="disabled"
              :placeholder="
                t('pages.workflow.mimic.businessDescriptor.columnField')
              "
              @update:value="updateField(index, { field: $event })"
            />
            <Input
              class="col-span-3"
              size="small"
              :value="field.title"
              :disabled="disabled"
              :placeholder="
                t('pages.workflow.mimic.businessDescriptor.columnTitle')
              "
              @update:value="updateField(index, { title: $event })"
            />
            <Select
              class="col-span-3"
              size="small"
              :value="field.controlType"
              :disabled="disabled"
              :options="CONTROL_TYPE_OPTIONS"
              @update:value="changeControlType(index, $event)"
            />
            <div class="col-span-3 flex items-center gap-1">
              <Button
                size="small"
                :disabled="disabled || index === 0"
                @click="moveField(index, -1)"
              >
                ↑
              </Button>
              <Button
                size="small"
                :disabled="disabled || index === fields.length - 1"
                @click="moveField(index, 1)"
              >
                ↓
              </Button>
              <Button
                size="small"
                danger
                :disabled="disabled"
                @click="removeField(index)"
              >
                ✕
              </Button>
            </div>
          </div>
          <div
            class="text-muted-foreground mt-1 flex flex-wrap items-center gap-x-3 gap-y-1 text-[11px]"
          >
            <Tag>{{ field.valueType }} / {{ field.valueShape }}</Tag>
            <span>
              {{ t('pages.workflow.mimic.businessDescriptor.operators') }}:
              {{ operatorOptions(field).join('、') || '-' }}
            </span>
            <label class="flex items-center gap-1">
              <Checkbox
                :checked="field.conditionable"
                :disabled="disabled || field.serverOwned"
                @update:checked="toggleConditionable(index, $event)"
              />
              {{ t('pages.workflow.mimic.businessDescriptor.conditionable') }}
            </label>
            <label class="flex items-center gap-1">
              <Checkbox
                :checked="field.permissionable"
                :disabled="disabled || field.serverOwned"
                @update:checked="updateField(index, { permissionable: $event })"
              />
              {{ t('pages.workflow.mimic.businessDescriptor.permissionable') }}
            </label>
            <label class="flex items-center gap-1">
              <Checkbox
                :checked="field.serverOwned"
                :disabled="disabled"
                @update:checked="toggleServerOwned(index, $event)"
              />
              {{ t('pages.workflow.mimic.businessDescriptor.serverOwned') }}
            </label>
          </div>
          <p
            v-if="field.unsupportedReason"
            class="mt-1 text-[11px] text-amber-600"
          >
            {{ field.unsupportedReason }}
          </p>
        </div>
      </div>

      <div class="flex flex-col gap-2">
        <TextArea
          :value="jsonText"
          :disabled="disabled"
          :auto-size="{ minRows: 20, maxRows: 34 }"
          @update:value="onJsonInput"
        />
        <Alert v-if="jsonError" type="error" show-icon :message="jsonError" />
        <div class="flex items-center justify-between gap-2">
          <p class="text-muted-foreground text-xs">
            {{ t('pages.workflow.mimic.businessDescriptor.jsonHint') }}
          </p>
          <Button
            size="small"
            type="primary"
            :disabled="disabled"
            @click="submit"
          >
            {{ t('pages.workflow.mimic.businessDescriptor.apply') }}
          </Button>
        </div>
      </div>
    </div>

    <Modal
      v-model:open="importOpen"
      :title="t('pages.workflow.mimic.businessDescriptor.importTitle')"
      :confirm-loading="importing"
      :ok-text="t('pages.workflow.mimic.businessDescriptor.importConfirm')"
      :cancel-text="t('pages.common.cancel')"
      @ok="confirmImport"
    >
      <Select
        v-model:value="importId"
        show-search
        :options="importList"
        :placeholder="
          t('pages.workflow.mimic.businessDescriptor.importPlaceholder')
        "
      />
      <Alert
        v-if="importError"
        class="mt-2"
        type="error"
        show-icon
        :message="importError"
      />
    </Modal>

    <!-- 全屏编辑与主编辑区共用 jsonText：校验并应用仍由主区域按钮触发 -->
    <Modal
      v-model:open="jsonFullscreen"
      :title="t('pages.workflow.mimic.businessDescriptor.fullscreenEdit')"
      width="min(1100px, 92vw)"
      :footer="null"
      destroy-on-close
    >
      <TextArea
        :value="jsonText"
        :disabled="disabled"
        class="h-[68vh]"
        @update:value="onJsonInput"
      />
      <Alert
        v-if="jsonError"
        class="mt-2"
        type="error"
        show-icon
        :message="jsonError"
      />
      <p class="text-muted-foreground mt-2 text-xs">
        {{ t('pages.workflow.mimic.businessDescriptor.jsonHint') }}
      </p>
    </Modal>
  </div>
</template>
