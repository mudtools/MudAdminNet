<script setup lang="ts">
import type { ChildNodeVo, HandlerAuthVo } from '@/api/workflow/designer/model';
import type { FormInstance } from 'antdv-next';

import { computed, ref, watch } from 'vue';

import { handlerFeedback } from '@/api/workflow/designer';
import { useVbenModal } from '@/components';
import { QuestionCircleOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  CheckboxGroup,
  DatePicker,
  Form,
  FormItem,
  Input,
  InputNumber,
  RadioGroup,
  Select,
  Tag,
  TextArea,
  Tooltip,
} from 'antdv-next';

import HandlerSelectModal from '../handler/handler-select-modal.vue';

defineOptions({ name: 'NodeExtList' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    /** 扩展项描述（node-ext 下发 childs） */
    formList?: ChildNodeVo[];
    /** 扩展属性值对象（code → value，与容器共享引用） */
    modelValue?: Record<string, any>;
  }>(),
  {
    disabled: false,
    formList: () => [],
    modelValue: () => ({}),
  },
);

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const formRef = ref<FormInstance>();
const form = computed(() => props.modelValue ?? {});

/** 兜底扩展项：候选池/挂起为关键字，指定人员存 storageId 列表（逗号串落库） */
const APPROVER_FALLBACK_CODE = 'ApproverFallback';
const fallbackModeDefs = [
  { labelKey: 'pages.workflow.designer.nodeExt.fallback.none', value: '' },
  {
    labelKey: 'pages.workflow.designer.nodeExt.fallback.candidate',
    value: 'candidate',
  },
  {
    labelKey: 'pages.workflow.designer.nodeExt.fallback.suspend',
    value: 'suspend',
  },
  {
    labelKey: 'pages.workflow.designer.nodeExt.fallback.static',
    value: 'static',
  },
];

const fallbackModeOptions = computed(() =>
  fallbackModeDefs.map((item) => ({
    label: t(item.labelKey),
    value: item.value,
  })),
);

const fallbackMode = computed(() => {
  const raw = form.value[APPROVER_FALLBACK_CODE];
  const text = Array.isArray(raw) ? raw[0] : raw;
  if (text === 'candidate' || text === 'suspend') return text;
  return text ? 'static' : '';
});

function applyFallbackMode(mode: unknown) {
  const value = String(mode ?? '');
  const code = APPROVER_FALLBACK_CODE;
  permissionRows.value[code] = [];
  if (value === 'candidate' || value === 'suspend') {
    form.value[code] = value;
    return;
  }
  if (value === 'static') {
    form.value[code] = [];
    openSelectDialog(code);
    return;
  }
  delete form.value[code];
}

/** 类型5（人员选择）已选回显行 */
const permissionRows = ref<Record<string, HandlerAuthVo[]>>({});
const itemCode = ref('');
let openedForm: null | Record<string, any> = null;
let loadVersion = 0;

const [SelectModal, selectModalApi] = useVbenModal({
  connectedComponent: HandlerSelectModal,
});

function openSelectDialog(code: string) {
  itemCode.value = code;
  openedForm = form.value;
  selectModalApi.setData({ selected: permissionRows.value[code] ?? [] });
  selectModalApi.open();
}

function handleUserSelect(rows: HandlerAuthVo[]) {
  const code = itemCode.value;
  // 节点已切换时丢弃旧弹窗结果，避免把上一节点人员写入下一节点。
  if (openedForm !== form.value) return;
  form.value[code] = rows.map((row) => row.storageId).filter(Boolean);
  permissionRows.value[code] = rows;
  openedForm = null;
}

function delPermission(code: string, row: HandlerAuthVo) {
  const rows = (permissionRows.value[code] ?? []).filter(
    (item) => item.storageId !== row.storageId,
  );
  permissionRows.value[code] = rows;
  form.value[code] = rows.map((item) => item.storageId).filter(Boolean);
}

function dictOptions(item: ChildNodeVo) {
  return (item.dict ?? []).map((dict) => ({
    label: dict.label,
    value: String(dict.value),
  }));
}

/** 类型6 数字字段归一（字符串 → number，与上游 initFormData 一致） */
function initFormData() {
  for (const item of props.formList) {
    if (item.type !== 6 || !item.code) continue;
    const value = form.value[item.code];
    if (
      value !== undefined &&
      value !== null &&
      value !== '' &&
      value !== 'null' &&
      value !== 'undefined'
    ) {
      const num = Number(value);
      if (!Number.isNaN(num)) form.value[item.code] = num;
    }
  }
}

/** 类型5 已选 storageId 名称回显（兜底「指定人员」复用同一行展示） */
async function loadHandlerNames() {
  const version = ++loadVersion;
  for (const item of props.formList) {
    if (!item.code) continue;
    const isHandlerItem =
      item.type === 5 || item.code === APPROVER_FALLBACK_CODE;
    if (!isHandlerItem) continue;
    const value = form.value[item.code];
    if (!Array.isArray(value) || value.length === 0) continue;
    try {
      const feedback = await handlerFeedback(value);
      if (version !== loadVersion) return;
      permissionRows.value[item.code] = feedback;
    } catch {
      if (version !== loadVersion) return;
      permissionRows.value[item.code] = value.map((storageId) => ({
        handlerName: String(storageId),
        storageId: String(storageId),
      }));
    }
  }
}

function resetForContextChange() {
  loadVersion += 1;
  permissionRows.value = {};
  openedForm = null;
  initFormData();
  void loadHandlerNames();
}

async function validate(): Promise<boolean> {
  try {
    await formRef.value?.validate();
    return true;
  } catch {
    return false;
  }
}

// 面板复用但节点/扩展表单切换时，清空旧节点人员回显并重新归一数字。
watch(
  [
    () => props.modelValue,
    () => props.formList.map((item) => `${item.code}:${item.type}`).join('|'),
    () => form.value[APPROVER_FALLBACK_CODE],
  ],
  resetForContextChange,
  { immediate: true },
);

defineExpose({ validate });
</script>

<template>
  <div>
    <Form
      ref="formRef"
      :model="form"
      :disabled="disabled"
      layout="horizontal"
      :label-col="{ style: { width: '140px' } }"
    >
      <FormItem
        v-for="item in formList"
        :key="item.code"
        :name="item.code"
        :rules="[
          {
            required: item.must,
            type: item.type === 5 ? 'array' : undefined,
            message: t('pages.workflow.designer.nodeExt.required', {
              label: item.label,
            }),
            trigger: ['blur', 'change'],
          },
        ]"
      >
        <template #label>
          <span>{{ item.label }}</span>
          <Tooltip
            v-if="[4, 5].includes(item.type) && item.desc"
            :title="item.desc"
          >
            <QuestionCircleOutlined class="ml-1 opacity-60" />
          </Tooltip>
        </template>
        <div
          v-if="item.code === APPROVER_FALLBACK_CODE"
          class="flex flex-col gap-2"
        >
          <Select
            :value="fallbackMode"
            :options="fallbackModeOptions"
            :placeholder="item.desc"
            :disabled="disabled"
            @update:value="applyFallbackMode"
          />
          <div
            v-if="fallbackMode === 'static'"
            class="flex flex-wrap items-center gap-2"
          >
            <Tag
              v-for="row in permissionRows[APPROVER_FALLBACK_CODE] ?? []"
              :key="row.storageId"
              :closable="!disabled"
              @close="delPermission(APPROVER_FALLBACK_CODE, row)"
            >
              {{ row.handlerName || row.storageId }}
            </Tag>
            <Button
              v-if="!disabled"
              type="primary"
              size="small"
              @click="openSelectDialog(APPROVER_FALLBACK_CODE)"
            >
              {{ $t('pages.workflow.designer.nodeExt.selectFallbackUser') }}
            </Button>
          </div>
        </div>
        <Input
          v-else-if="item.type === 1"
          v-model:value="form[item.code!]"
          :placeholder="item.desc"
        />
        <TextArea
          v-else-if="item.type === 2"
          v-model:value="form[item.code!]"
          :rows="2"
          :placeholder="item.desc"
        />
        <Select
          v-else-if="item.type === 3"
          v-model:value="form[item.code!]"
          :options="dictOptions(item)"
          :mode="item.multiple ? 'multiple' : undefined"
          :placeholder="item.desc"
          allow-clear
        />
        <RadioGroup
          v-else-if="item.type === 4 && !item.multiple"
          v-model:value="form[item.code!]"
          :options="dictOptions(item)"
        />
        <CheckboxGroup
          v-else-if="item.type === 4 && item.multiple"
          v-model:value="form[item.code!]"
          :options="dictOptions(item)"
        />
        <div
          v-else-if="item.type === 5"
          class="flex flex-wrap items-center gap-2"
        >
          <Tag
            v-for="row in permissionRows[item.code!] ?? []"
            :key="row.storageId"
            :closable="!disabled"
            @close="delPermission(item.code!, row)"
          >
            {{ row.handlerName || row.storageId }}
          </Tag>
          <Button
            v-if="!disabled"
            type="primary"
            size="small"
            @click="openSelectDialog(item.code!)"
          >
            {{ $t('pages.workflow.designer.nodeExt.selectHandler') }}
          </Button>
        </div>
        <InputNumber
          v-else-if="item.type === 6"
          v-model:value="form[item.code!]"
          :placeholder="item.desc"
          :precision="0"
          :step="1"
          :min="0"
          class="w-full"
        />
        <DatePicker
          v-else-if="item.type === 7"
          v-model:value="form[item.code!]"
          :placeholder="item.desc"
          show-time
          value-format="YYYY-MM-DD HH:mm:ss"
          class="w-full"
        />
      </FormItem>
    </Form>
    <SelectModal @finish="handleUserSelect" />
  </div>
</template>
