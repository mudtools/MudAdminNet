<script setup lang="ts">
import type { CategoryTree } from '@/api/workflow/category/model';
import type { ListenerVo } from '@/api/workflow/designer/model';
import type { FormInstance, Rule } from 'antdv-next';

import { onMounted, ref } from 'vue';

import { categoryTree } from '@/api/workflow/category';
import { listenerList } from '@/api/workflow/designer';
import { QuestionCircleOutlined } from '@antdv-next/icons';
import {
  Form,
  FormItem,
  Input,
  Radio,
  RadioGroup,
  Tooltip,
  TreeSelect,
} from 'antdv-next';

import ListenerRows from '../../property/listener-rows.vue';

defineOptions({ name: 'BaseInfoPanel' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    /** 定义级表单（与页面壳共享引用） */
    modelValue?: Record<string, any>;
  }>(),
  { disabled: false, modelValue: () => ({}) },
);

const emit = defineEmits<{
  /** 模型切换（页面壳负责重置画布节点） */
  (e: 'modelChange', model: string): void;
}>();

const formRef = ref<FormInstance>();
const form = props.modelValue;
form.listenerRows ??= [];

const categories = ref<CategoryTree[]>([]);
const listeners = ref<ListenerVo[]>([]);

/** 移动端不支持选择模型：新增默认仿钉钉 */
const isMobile = window.innerWidth <= 768;
/** 已保存的定义不允许再改模型 */
const modelLocked = Boolean(form.definitionId) || isMobile;

const modelCards = [
  {
    value: 'CLASSICS',
    title: '经典模型',
    desc: '自由拖拽连线，灵活编排流程',
  },
  {
    value: 'MIMIC',
    title: '仿钉钉模型',
    desc: '类钉钉审批流，上下结构布局',
  },
];

const rules: Record<string, Rule[]> = {
  modelValue: [{ required: true, message: '设计器模型不能为空' }],
  flowCode: [{ required: true, message: '流程编码不能为空', trigger: 'blur' }],
  flowName: [{ required: true, message: '流程名称不能为空', trigger: 'blur' }],
  formCustom: [
    { required: true, message: '请选择审批表单是否自定义', trigger: 'change' },
  ],
};

function handleModelChange(value: string) {
  emit('modelChange', value);
}

async function validate(): Promise<boolean> {
  try {
    await formRef.value?.validate();
    return true;
  } catch {
    return false;
  }
}

onMounted(async () => {
  if (isMobile && !form.definitionId) {
    form.modelValue = 'MIMIC';
  }
  categories.value = await categoryTree();
  listeners.value = await listenerList();
});

defineExpose({ validate });
</script>

<template>
  <Form ref="formRef" :model="form" :rules="rules" :disabled="disabled">
    <div class="mb-2 text-base font-medium">基本配置</div>
    <FormItem label="流程编码" name="flowCode">
      <Input v-model:value="form.flowCode" placeholder="请输入流程编码" />
    </FormItem>
    <FormItem label="流程名称" name="flowName">
      <Input v-model:value="form.flowName" placeholder="请输入流程名称" />
    </FormItem>
    <FormItem label="设计器模型" name="modelValue">
      <div class="flex gap-3">
        <div
          v-for="card in modelCards"
          :key="card.value"
          class="flex-1 cursor-pointer rounded-md border p-3 transition-colors"
          :class="
            form.modelValue === card.value
              ? 'border-primary bg-primary/5'
              : 'border-border'
          "
          :style="modelLocked ? 'cursor: not-allowed; opacity: 0.6' : ''"
          @click="
            !modelLocked &&
            form.modelValue !== card.value &&
            ((form.modelValue = card.value), handleModelChange(card.value))
          "
        >
          <div class="font-medium">{{ card.title }}</div>
          <div class="mt-1 text-xs opacity-60">{{ card.desc }}</div>
        </div>
      </div>
      <div class="mt-1 text-xs text-amber-500">
        {{
          isMobile
            ? '移动端不支持选择模型，如果新增默认仿钉钉'
            : '切换后重置节点，保存后不支持修改！'
        }}
      </div>
    </FormItem>
    <FormItem label="流程类别" name="categoryId">
      <TreeSelect
        v-model:value="form.categoryId"
        :tree-data="categories"
        :field-names="{ label: 'label', value: 'id', children: 'children' }"
        placeholder="请选择流程类别"
        allow-clear
        tree-default-expand-all
      />
    </FormItem>
    <FormItem label="自定义表单" name="formCustom">
      <RadioGroup v-model:value="form.formCustom">
        <Radio value="N">
          否
          <Tooltip title="填写审批页面路径">
            <QuestionCircleOutlined class="ml-1 opacity-60" />
          </Tooltip>
        </Radio>
        <Radio value="Y" disabled>
          是
          <Tooltip
            title="在线表单设计待立项（S4，见 docs/workflow-bugfix-and-enhancement-plan.md §9）；当前请使用业务表单路径"
          >
            <QuestionCircleOutlined class="ml-1 opacity-60" />
          </Tooltip>
        </Radio>
      </RadioGroup>
    </FormItem>
    <FormItem v-if="form.formCustom !== 'Y'" label="表单路径" name="formPath">
      <Input v-model:value="form.formPath" placeholder="请输入审批表单路径" />
    </FormItem>
    <FormItem v-else label="表单唯一标识" name="formKey">
      <Input v-model:value="form.formKey" placeholder="如 formCode+version" />
    </FormItem>
    <div class="mt-4 mb-2 text-base font-medium">监听器配置</div>
    <ListenerRows
      :rows="form.listenerRows"
      :listeners="listeners"
      :disabled="disabled"
      required
    />
  </Form>
</template>
