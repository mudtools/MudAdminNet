<!-- 受控在线表单设计器：FcDesigner 拖拽 + JSON/公式/联动/AI，父层持有 Schema 真源 -->
<script setup lang="ts">
import type { FormRuleSchema } from '@mud/workflow/core';

import {
  computed,
  defineAsyncComponent,
  getCurrentInstance,
  ref,
  toRef,
} from 'vue';
import { useRoute } from 'vue-router';

import { HIDDEN_DESIGNER_ITEMS } from '@mud/workflow/core';
import { loadFormRuntime } from '@mud/workflow/views/start';
import { Button, Space } from 'antdv-next';

import { useFormAiMode } from '../composables/use-form-ai-mode';
import { useFormControlMode } from '../composables/use-form-control-mode';
import { useFormFormulaMode } from '../composables/use-form-formula-mode';
import { useFormJsonMode } from '../composables/use-form-json-mode';
import { useFormSchemaEditor } from '../composables/use-form-schema-editor';
import { installDesignerControls } from './designer-controls';
import FormAiDialog from './form-ai-dialog.vue';
import FormControlDialog from './form-control-dialog.vue';
import FormFormulaDialog from './form-formula-dialog.vue';
import FormJsonDialog from './form-json-dialog.vue';

// 设计器自带样式写死浅色字面量，暗色模式由 fc-designer-dark.css 按宿主 --ant-* token 覆盖
import 'form-create-antd-designer-next/src/style/index.css';
import './fc-designer-dark.css';

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    modelValue: FormRuleSchema;
    readonly?: boolean;
  }>(),
  { disabled: false, readonly: false },
);

const emit = defineEmits<{
  'update:modelValue': [FormRuleSchema];
  validation: [string[]];
}>();

const currentApp = getCurrentInstance()?.appContext.app;

/**
 * 设计器模板与画布都通过 resolveComponent('a-layout' / 'aInput' ...) 解析 antdv 组件，
 * 解析走宿主应用上下文；loadFormRuntime 会把 antdv-next 幂等注册到当前应用。
 * 设计器模块加载后追加自定义控件（人员/部门/字典/金额）的面板项与画布预览组件。
 */
const FcDesigner = defineAsyncComponent(async () => {
  await loadFormRuntime(currentApp);
  const designer = await import('form-create-antd-designer-next');
  installDesignerControls(designer.default);
  return designer.default;
});

/** 面板裁剪按共享控件清单派生：闭合项隐藏（子表单『表格表单』等仍在闭合清单内）。 */
const designerConfig = {
  hiddenItem: HIDDEN_DESIGNER_ITEMS,
};
const designerRef = ref();
const interactionDisabled = computed(() => props.readonly || props.disabled);
const isInteractionDisabled = () => interactionDisabled.value;

const { applySchema, getSchema, handleChange, validate } = useFormSchemaEditor({
  designer: designerRef,
  disabled: interactionDisabled,
  modelValue: toRef(props, 'modelValue'),
  onUpdate: (value) => emit('update:modelValue', value),
  onValidation: (errors) => emit('validation', errors),
});

defineExpose({ applySchema, getSchema, validate });

/* ---------------- 四个高级模式：逻辑各自组合式，壳只编排 ---------------- */
const { applyJson, jsonEditorMode, jsonOpen, jsonText, openJson } =
  useFormJsonMode({
    applySchema,
    disabled: isInteractionDisabled,
    getSchema,
  });

const {
  applyFormula,
  formulaError,
  formulaExpr,
  formulaOptions,
  formulaOpen,
  formulaStrict,
  formulaTarget,
  onFormulaTargetChange,
  openFormula,
} = useFormFormulaMode({
  applySchema,
  disabled: isInteractionDisabled,
  getSchema,
});

const {
  controlCondition,
  controlConditionOptions,
  controlEntries,
  controlError,
  controlMethod,
  controlMethodOptions,
  controlNeedsValue,
  controlOpen,
  controlSourceKey,
  controlSourceOptions,
  controlTarget,
  controlTargetOptions,
  controlValue,
  controlValueType,
  controlValueTypeOptions,
  controlEntryText,
  editControl,
  onControlConditionChange,
  openControl,
  applyControl,
  removeControl,
  resetControlEditor,
} = useFormControlMode({
  applySchema,
  disabled: isInteractionDisabled,
  getSchema,
});

const route = useRoute();
const { aiLoading, aiOpen, aiPrompt, generateByAi, openAi } = useFormAiMode({
  disabled: isInteractionDisabled,
  // AI 接口的表单 id 可选；表单库沿用路由 id，复用工作台时仍可基于当前画布增量生成
  formId: route.query.id === undefined ? undefined : String(route.query.id),
  getSchema,
  // AI 产物先落到 JSON 复核弹窗，再按存储契约归一化入库
  onGenerated: (schema) => {
    jsonText.value = JSON.stringify(schema, null, 2);
    jsonOpen.value = true;
  },
});
</script>

<template>
  <div class="workflow-form-designer">
    <div class="designer-toolbar">
      <Space>
        <Button v-if="!interactionDisabled" @click="openJson">
          {{ $t('pages.workflow.form.json.mode') }}
        </Button>
        <Button v-if="!interactionDisabled" @click="openFormula">
          {{ $t('pages.workflow.form.formula.tab') }}
        </Button>
        <Button v-if="!interactionDisabled" @click="openControl">
          {{ $t('pages.workflow.form.control.tab') }}
        </Button>
        <Button v-if="!interactionDisabled" @click="openAi">
          {{ $t('pages.workflow.form.ai.button') }}
        </Button>
      </Space>
    </div>

    <div class="designer-body">
      <FcDesigner
        ref="designerRef"
        height="100%"
        :disabled="interactionDisabled"
        :config="designerConfig"
        @change="handleChange"
      />
    </div>

    <FormJsonDialog
      v-model:open="jsonOpen"
      v-model:text="jsonText"
      :mode="jsonEditorMode"
      @apply="applyJson"
    />

    <FormFormulaDialog
      v-model:open="formulaOpen"
      v-model:expr="formulaExpr"
      v-model:strict="formulaStrict"
      v-model:target="formulaTarget"
      :error="formulaError"
      :options="formulaOptions"
      @target-change="onFormulaTargetChange"
      @apply="applyFormula"
    />

    <FormControlDialog
      v-model:open="controlOpen"
      v-model:source-key="controlSourceKey"
      v-model:target="controlTarget"
      v-model:method="controlMethod"
      v-model:condition="controlCondition"
      v-model:value-type="controlValueType"
      v-model:value="controlValue"
      :entries="controlEntries"
      :entries-text="controlEntryText"
      :error="controlError"
      :needs-value="controlNeedsValue"
      :method-options="controlMethodOptions"
      :condition-options="controlConditionOptions"
      :source-options="controlSourceOptions"
      :target-options="controlTargetOptions"
      :value-type-options="controlValueTypeOptions"
      @reset="resetControlEditor"
      @edit="editControl"
      @remove="removeControl"
      @condition-change="onControlConditionChange"
      @apply="applyControl"
    />

    <FormAiDialog
      v-model:open="aiOpen"
      v-model:prompt="aiPrompt"
      :loading="aiLoading"
      @generate="generateByAi"
    />
  </div>
</template>

<style scoped>
.workflow-form-designer {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.designer-toolbar {
  display: flex;
  justify-content: flex-end;
  padding-bottom: 12px;
}

.designer-body {
  flex: 1;
  min-height: 0;
  overflow: hidden;
  border: 1px solid var(--ant-color-border);
  border-radius: 8px;
}
</style>
