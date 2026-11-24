<!-- 在线表单设计器：FcDesigner 拖拽 + JSON 高级模式；保存前走统一 rule 校验 -->
<script setup lang="ts">
import type { FlowFormVo } from '@/api/workflow/form/model';

import type { FormRuleSchema } from './components/rule-schema';

import {
  computed,
  defineAsyncComponent,
  getCurrentInstance,
  nextTick,
  onBeforeUnmount,
  onMounted,
  ref,
  watch,
} from 'vue';
import { onBeforeRouteLeave, useRoute, useRouter } from 'vue-router';

import {
  flowFormAiSchema,
  flowFormInfo,
  flowFormPublish,
  flowFormSaveContent,
} from '@/api/workflow/form';
import { useAccess } from '@/components/access';
import {
  Alert,
  Button,
  message,
  Modal,
  Select,
  Space,
  Spin,
  Switch,
  Tag,
  TextArea,
} from 'antdv-next';
import JsonEditorVue from 'json-editor-vue';

import { loadFormRuntime } from '../components/form-runtime';
import { installDesignerControls } from './components/designer-controls';
import {
  extractFormulaReferences,
  validateFormulaExpression,
} from './components/formula';
import {
  emptyFormRule,
  HIDDEN_DESIGNER_ITEMS,
  normalizeFormRule,
  parseFormRule,
  stringifyFormRule,
  toDesignerRule,
  validateFormRule,
} from './components/rule-schema';

// 设计器自带样式写死浅色字面量，暗色模式由 fc-designer-dark.css 按宿主 --ant-* token 覆盖
import 'form-create-antd-designer-next/src/style/index.css';
import './components/fc-designer-dark.css';

const jsonEditorMode: any = 'text';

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
  return designer;
});

const route = useRoute();
const router = useRouter();
const { hasAccessByCodes } = useAccess();

/** 表单 id 为雪花 id，超出 Number 安全整数范围，必须保持字符串 */
const formId = String(route.query.id ?? '');
const forceReadonly = route.query.readonly === '1';

const loading = ref(true);
const saving = ref(false);
const form = ref<FlowFormVo>();
const schema = ref<FormRuleSchema>(emptyFormRule());
const designerRef = ref<any>();
const dirty = ref(false);

const readonly = computed(
  () =>
    forceReadonly ||
    ((form.value?.isPublish ?? 0) !== 0 && !form.value?.hasDraft),
);

/**
 * 面板裁剪按共享控件清单派生：闭合项隐藏（子表单『表格表单』等仍在闭合清单内）。
 * 保存侧白名单与面板同源，避免"能拖但存不了"。
 */
const designerConfig = {
  hiddenItem: HIDDEN_DESIGNER_ITEMS,
};

async function load() {
  loading.value = true;
  try {
    const detail = await flowFormInfo(formId);
    form.value = detail;
    schema.value = parseFormRule(detail.formContent);
    await nextTick();
    applyToDesigner(schema.value);
  } finally {
    loading.value = false;
  }
}

/**
 * FcDesigner 是异步组件，load() 返回时它可能尚未挂载，此时 `designerRef` 为空，
 * setRule 会被静默丢弃并保留设计器自带的演示组件。
 * 监听实例就绪后再回填一次，确保打开既有表单时画布与 rule 一致。
 */
watch(
  designerRef,
  async (designer) => {
    if (!designer) {
      return;
    }
    await nextTick();
    applyToDesigner(schema.value);
  },
  { immediate: true },
);

function applyToDesigner(value: FormRuleSchema) {
  const designer = designerRef.value;
  if (!designer) {
    return;
  }
  // 存储契约 → 设计器：必填规则还原为设计器的 $required 开关
  const rule = toDesignerRule(value).rule ?? [];
  designer.setRule?.(rule);
  designer.setOption?.(value.option ?? {});
  designer.disabled?.(readonly.value);
}

/** 取设计器当前内容并包装（设计器未就绪时回退已有 schema） */
function currentSchema(): FormRuleSchema {
  const designer = designerRef.value;
  // 设计器产物 → 存储契约：$required/effect 等引擎键归一化后再校验与落库
  return normalizeFormRule({
    ...schema.value,
    rule: designer?.getRule?.() ?? schema.value.rule,
    option: designer?.getOption?.() ?? schema.value.option,
  });
}

async function save(silent = false): Promise<boolean> {
  if (readonly.value) {
    message.warning('已发布/已失效的表单不可修改，请复制新版本');
    return false;
  }
  const next = currentSchema();
  const errors = validateFormRule(next);
  if (errors.length > 0) {
    message.error(errors[0]);
    return false;
  }
  saving.value = true;
  try {
    await flowFormSaveContent(formId, stringifyFormRule(next));
    schema.value = next;
    dirty.value = false;
    if (!silent) {
      message.success('保存成功');
    }
    return true;
  } finally {
    saving.value = false;
  }
}

async function publish() {
  if (!(await save(true))) {
    return;
  }
  await flowFormPublish(formId);
  message.success('发布成功');
  await load();
}

/* ---------------- JSON 高级模式 ---------------- */
const jsonOpen = ref(false);
const jsonText = ref('');

function openJson() {
  jsonText.value = JSON.stringify(currentSchema(), null, 2);
  jsonOpen.value = true;
}

function applyJson() {
  let parsed: FormRuleSchema;
  try {
    parsed = JSON.parse(jsonText.value);
  } catch {
    message.error('JSON 格式非法');
    return;
  }
  // JSON 模式同样按存储契约归一化（允许粘贴 $required 等引擎键）
  const normalized = normalizeFormRule(parsed);
  const errors = validateFormRule(normalized);
  if (errors.length > 0) {
    message.error(errors[0]);
    return;
  }
  schema.value = normalized;
  applyToDesigner(normalized);
  dirty.value = true;
  jsonOpen.value = false;
  message.success('已应用到设计器，保存后生效');
}

function back() {
  router.push('/workflow/form');
}

/* ---------------- 字段公式 ---------------- */
const formulaOpen = ref(false);
const formulaTarget = ref('');
const formulaExpr = ref('');
const formulaStrict = ref(false);
const formulaError = ref('');
const formulaFields = ref<Array<{ field: string; title: string }>>([]);
const formulaOptions = computed(() =>
  formulaFields.value.map((item) => ({
    label: `${item.title}（${item.field}）`,
    value: item.field,
  })),
);

/** 可配置公式的根层字段（布局容器同层展开；子表单行内字段不支持） */
const FORMULA_EXCLUDED_TYPES = new Set([
  'aAlert',
  'aDivider',
  'checkbox',
  'col',
  'div',
  'fcRow',
  'fcTitle',
  'group',
  'slider',
  'subForm',
  'upload',
]);

function collectFormulaFields(
  nodes: any[],
  insideSubForm = false,
  target: Array<{ field: string; title: string }> = [],
) {
  for (const node of Array.isArray(nodes) ? nodes : []) {
    if (!node || typeof node !== 'object') {
      continue;
    }
    if (Array.isArray(node.children)) {
      collectFormulaFields(node.children, insideSubForm, target);
    }
    if (
      !insideSubForm &&
      typeof node.field === 'string' &&
      !FORMULA_EXCLUDED_TYPES.has(node.type)
    ) {
      target.push({
        field: node.field,
        title: typeof node.title === 'string' ? node.title : node.field,
      });
    }
    const subRules = node.props?.rule;
    if (Array.isArray(subRules)) {
      collectFormulaFields(subRules, true, target);
    }
  }
  return target;
}

/** 根层全部字段名（公式引用可指向任意根层字段） */
function collectRootFieldNames(nodes: any[], target = new Set<string>()) {
  for (const node of Array.isArray(nodes) ? nodes : []) {
    if (!node || typeof node !== 'object') {
      continue;
    }
    if (Array.isArray(node.children)) {
      collectRootFieldNames(node.children, target);
    }
    if (typeof node.field === 'string') {
      target.add(node.field);
    }
  }
  return target;
}

function findFormulaNode(nodes: any[], field: string): any | undefined {
  for (const node of Array.isArray(nodes) ? nodes : []) {
    if (!node || typeof node !== 'object') {
      continue;
    }
    if (node.field === field) {
      return node;
    }
    const child = Array.isArray(node.children)
      ? findFormulaNode(node.children, field)
      : undefined;
    if (child) {
      return child;
    }
  }
  return undefined;
}

function loadFormula(current = currentSchema(), field = formulaTarget.value) {
  const node = findFormulaNode(current.rule ?? [], field);
  formulaExpr.value =
    typeof node?.calculate?.expr === 'string' ? node.calculate.expr : '';
  formulaStrict.value = node?.calculate?.strict === true;
}

function openFormula() {
  const current = currentSchema();
  formulaFields.value = collectFormulaFields(current.rule ?? []);
  if (formulaFields.value.length === 0) {
    message.warning('当前表单没有可配置公式的字段');
    return;
  }
  formulaTarget.value =
    formulaFields.value.find((item) => item.field === formulaTarget.value)
      ?.field ?? formulaFields.value[0]!.field;
  formulaError.value = '';
  loadFormula(current);
  formulaOpen.value = true;
}

function onFormulaTargetChange() {
  formulaError.value = '';
  loadFormula();
}

function applyFormula() {
  const field = formulaTarget.value;
  const expression = formulaExpr.value.trim();
  const next = currentSchema();
  const node = findFormulaNode(next.rule ?? [], field);
  if (!node) {
    formulaError.value = '目标字段已不存在，请重新选择';
    return;
  }
  if (!expression) {
    delete node.calculate;
  } else {
    const syntax = validateFormulaExpression(expression);
    if (syntax) {
      formulaError.value = syntax;
      return;
    }
    const available = collectRootFieldNames(next.rule ?? []);
    for (const reference of extractFormulaReferences(expression)) {
      if (reference === field) {
        formulaError.value = '公式不能引用自身';
        return;
      }
      if (!available.has(reference)) {
        formulaError.value = `公式引用了不存在的字段 ${reference}`;
        return;
      }
    }
    node.calculate = formulaStrict.value
      ? { expr: expression, strict: true }
      : { expr: expression };
  }

  const errors = validateFormRule(next);
  if (errors.length > 0) {
    formulaError.value = errors[0]!;
    return;
  }
  schema.value = next;
  applyToDesigner(next);
  dirty.value = true;
  formulaOpen.value = false;
  message.success('公式已应用，保存后生效');
}

/* ---------------- AI 生成 ---------------- */
const aiOpen = ref(false);
const aiPrompt = ref('');
const aiLoading = ref(false);

function openAi() {
  aiPrompt.value = '';
  aiOpen.value = true;
}

async function generateByAi() {
  const prompt = aiPrompt.value.trim();
  if (prompt.length < 5) {
    message.warning('请至少输入 5 个字符的表单需求描述');
    return;
  }
  if (prompt.length > 2000) {
    message.warning('表单需求描述不能超过 2000 个字符');
    return;
  }
  aiLoading.value = true;
  try {
    const current = currentSchema();
    const result = await flowFormAiSchema(formId, {
      prompt,
      // 当前画布内容作为增量基线，避免覆盖尚未保存的调整
      existingSchema: current.rule?.length
        ? stringifyFormRule(current)
        : undefined,
    });
    if (!result.success || !result.schema) {
      message.error(result.message || 'AI 未返回可用的表单结构');
      return;
    }
    let parsed: FormRuleSchema;
    try {
      parsed = JSON.parse(result.schema);
    } catch {
      message.error('AI 返回的内容不是合法 JSON，请调整描述后重试');
      return;
    }
    aiOpen.value = false;
    jsonText.value = JSON.stringify(parsed, null, 2);
    jsonOpen.value = true;
    message.success(
      result.modelKey
        ? `已生成（模型 ${result.modelKey}），请检查后应用`
        : '已生成，请检查后应用',
    );
  } catch (error) {
    console.error(error);
  } finally {
    aiLoading.value = false;
  }
}

function beforeUnload(event: BeforeUnloadEvent) {
  if (dirty.value) {
    event.preventDefault();
  }
}

onBeforeRouteLeave(() => {
  if (dirty.value) {
    return window.confirm('存在未保存的表单改动，确认离开？');
  }
  return true;
});

onMounted(async () => {
  window.addEventListener('beforeunload', beforeUnload);
  await load();
});
onBeforeUnmount(() => window.removeEventListener('beforeunload', beforeUnload));
</script>

<template>
  <div class="workflow-form-design">
    <div class="design-header">
      <Space>
        <Button @click="back">返回</Button>
        <span class="text-base font-medium">
          {{ form?.formName || '表单设计' }}
        </span>
        <Tag>{{ form?.formCode }}</Tag>
        <Tag>{{ form?.version }}</Tag>
        <Tag
          :color="
            form?.isPublish === 1
              ? form?.hasDraft
                ? 'warning'
                : 'success'
              : form?.isPublish === 9
                ? 'error'
                : 'default'
          "
        >
          {{
            form?.isPublish === 1
              ? form?.hasDraft
                ? '草稿待发布'
                : '已发布'
              : form?.isPublish === 9
                ? '已失效'
                : '未发布'
          }}
        </Tag>
      </Space>
      <Space>
        <Button @click="openJson">JSON 模式</Button>
        <template v-if="!readonly">
          <Button
            v-if="hasAccessByCodes(['workflow:form:edit'])"
            @click="openFormula"
          >
            字段公式
          </Button>
          <Button
            v-if="hasAccessByCodes(['workflow:form:edit'])"
            @click="openAi"
          >
            AI 生成
          </Button>
          <Button :loading="saving" @click="save()">保存草稿</Button>
          <Button
            v-if="hasAccessByCodes(['workflow:form:publish'])"
            type="primary"
            :loading="saving"
            @click="publish"
          >
            保存并发布
          </Button>
        </template>
      </Space>
    </div>

    <div v-if="loading" class="flex h-[70vh] items-center justify-center">
      <Spin />
    </div>
    <div v-else class="design-body">
      <FcDesigner
        ref="designerRef"
        height="100%"
        :disabled="readonly"
        :config="designerConfig"
        @change="dirty = true"
      />
    </div>

    <Modal
      v-model:open="jsonOpen"
      title="表单规则 JSON"
      width="820px"
      ok-text="应用到设计器"
      @ok="applyJson"
    >
      <div class="h-[520px] w-full">
        <JsonEditorVue
          v-model="jsonText"
          class="h-full"
          :mode="jsonEditorMode"
          :main-menu-bar="false"
          :status-bar="false"
        />
      </div>
    </Modal>

    <Modal
      v-model:open="formulaOpen"
      title="字段公式"
      width="620px"
      ok-text="应用公式"
      @ok="applyFormula"
    >
      <div class="flex flex-col gap-3">
        <div>
          <div class="text-muted-foreground mb-1 text-xs">
            目标字段（公式结果在发起/办理时由服务端重算并写回）
          </div>
          <Select
            v-model:value="formulaTarget"
            class="w-full"
            show-search
            option-filter-prop="label"
            :options="formulaOptions"
            @change="onFormulaTargetChange"
          />
        </div>
        <div>
          <div class="text-muted-foreground mb-1 text-xs">
            表达式：支持 + - * / %、括号与 round/abs/min/max/sum/dateDiff/concat
            等函数；字段名直接引用。示例：round(price * quantity, 2)
          </div>
          <TextArea
            v-model:value="formulaExpr"
            :rows="4"
            :maxlength="512"
            placeholder="例如：round(price * quantity, 2)"
          />
        </div>
        <div class="flex items-center gap-2">
          <Switch v-model:checked="formulaStrict" size="small" />
          <span>严格模式：提交值与服务端重算值不一致时拒绝</span>
        </div>
        <Alert
          v-if="formulaError"
          type="error"
          show-icon
          :message="formulaError"
        />
        <div class="text-muted-foreground text-xs">
          清空表达式并应用可移除该字段公式；公式只引用同层字段，不支持 Bean
          调用与循环引用。
        </div>
      </div>
    </Modal>

    <Modal
      v-model:open="aiOpen"
      title="AI 生成表单结构"
      width="640px"
      ok-text="生成"
      :confirm-loading="aiLoading"
      @ok="generateByAi"
    >
      <div class="text-muted-foreground mb-2 text-xs">
        描述业务表单的字段与校验，生成结果会先放入 JSON
        审查弹窗，确认后再应用到设计器； 当前画布内容会作为增量调整基线。
      </div>
      <TextArea
        v-model:value="aiPrompt"
        :rows="8"
        :maxlength="2000"
        show-count
        placeholder="例如：请假申请单，包含申请人、部门、请假类型（事假/病假/年假）、开始时间、结束时间、请假天数、请假事由；天数必填且大于 0"
      />
    </Modal>
  </div>
</template>

<style scoped>
.workflow-form-design {
  display: flex;
  flex-direction: column;
  height: calc(100vh - 100px);
  padding: 12px;
}

.design-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding-bottom: 12px;
}

.design-body {
  flex: 1;
  min-height: 0;
  overflow: hidden;
  border: 1px solid var(--ant-color-border);
  border-radius: 8px;
}
</style>
