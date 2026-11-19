<script setup lang="ts">
import type { FormInstance } from 'antdv-next';

import type { ChildNodeVo, HandlerAuthVo } from '@/api/workflow/designer/model';

import { computed, onMounted, ref } from 'vue';

import { useVbenModal } from '@/components';
import { handlerFeedback } from '@/api/workflow/designer';
import { QuestionCircleOutlined } from '@antdv-next/icons';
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

const formRef = ref<FormInstance>();
const form = computed(() => props.modelValue ?? {});

/** 类型5（人员选择）已选回显行 */
const permissionRows = ref<Record<string, HandlerAuthVo[]>>({});
const itemCode = ref('');

const [SelectModal, selectModalApi] = useVbenModal({
  connectedComponent: HandlerSelectModal,
});

function openSelectDialog(code: string) {
  itemCode.value = code;
  selectModalApi.setData({ selected: permissionRows.value[code] ?? [] });
  selectModalApi.open();
}

function handleUserSelect(rows: HandlerAuthVo[]) {
  const code = itemCode.value;
  form.value[code] = rows.map((row) => row.storageId).filter(Boolean);
  permissionRows.value[code] = rows;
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

/** 类型5 已选 storageId 名称回显 */
async function loadHandlerNames() {
  for (const item of props.formList) {
    if (item.type !== 5 || !item.code) continue;
    const value = form.value[item.code];
    if (Array.isArray(value) && value.length > 0) {
      permissionRows.value[item.code] = await handlerFeedback(value);
    }
  }
}

async function validate(): Promise<boolean> {
  try {
    await formRef.value?.validate();
    return true;
  } catch {
    return false;
  }
}

onMounted(() => {
  initFormData();
  loadHandlerNames();
});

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
            message: `请完善${item.label}`,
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
        <Input
          v-if="item.type === 1"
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
            选择办理人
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
