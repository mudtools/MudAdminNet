<script setup lang="ts">
import type { DefJson, TreeVo } from '@/api/workflow/designer/model';

import { computed, defineAsyncComponent, onMounted, reactive, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { workflowDefinitionInfo } from '@/api/workflow/definition';
import { queryDef, queryDefById } from '@/api/workflow/designer';
import { useTabs } from '@/hooks';
import { ArrowLeftOutlined } from '@antdv-next/icons';
import {
  Alert,
  Button,
  Input,
  Modal,
  Select,
  Spin,
  Tag,
  TreeSelect,
} from 'antdv-next';

import MimicDesigner from '../components/designer/mimic/MimicDesigner.vue';
import {
  FlowParseError,
  parseDefinition,
} from '../components/designer/mimic/model/parse';
import FlowPreviewList from '../components/designer/mimic/preview/FlowPreviewList.vue';

defineOptions({ name: 'WorkflowProcessDefinitionDesign' });

// 经典设计器/预览（LogicFlow）按需加载，避免进入 MIMIC 时下载图引擎
const DefinitionPreview = defineAsyncComponent(
  () => import('../components/designer/classic/DefinitionPreview.vue'),
);
const FlowDesigner = defineAsyncComponent(
  () => import('../components/designer/classic/flow-designer.vue'),
);

const route = useRoute();
const router = useRouter();
const { closeCurrentTab } = useTabs();

const definitionId = (route.query.definitionId as string) || null;
const previewRequested = route.query.mode === 'preview';

const loading = ref(true);
const loadError = ref('');
const def = ref<DefJson | null>(null);
const categoryList = ref<TreeVo[]>([]);
const formPathList = ref<TreeVo[]>([]);
const newVisible = ref(false);
const newConfirmed = ref(false);

const newForm = reactive({
  category: undefined as string | undefined,
  flowCode: '',
  flowName: '',
  formPath: '',
  model: 'MIMIC',
});

const modelValue = computed(() =>
  newConfirmed.value ? newForm.model : (def.value?.modelValue ?? 'MIMIC'),
);
const isMimic = computed(() => modelValue.value.toUpperCase() === 'MIMIC');

const previewMode = computed(
  () =>
    Boolean(definitionId) &&
    (previewRequested ||
      def.value?.isPublish === 1 ||
      (def.value?.isPublish !== undefined && def.value.isPublish !== 0)),
);

const mimicPreview = computed(() => {
  if (!def.value) return { document: null, error: '' };
  try {
    return { document: parseDefinition(def.value), error: '' };
  } catch (error) {
    if (error instanceof FlowParseError) {
      return {
        document: null,
        error: error.issues
          .map((issue) =>
            issue.nodeCode
              ? `${issue.message}（${issue.nodeCode}）`
              : issue.message,
          )
          .join('；'),
      };
    }
    return {
      document: null,
      error: (error as { message?: string })?.message ?? '流程结构解析失败',
    };
  }
});

const initialInfo = computed(() => ({
  category: newForm.category,
  flowCode: newForm.flowCode,
  flowName: newForm.flowName,
  formPath: newForm.formPath,
}));

const initialClassicDef = computed<DefJson | null>(() => {
  if (!def.value) return null;
  return {
    ...def.value,
    modelValue: 'CLASSICS',
    flowCode: newForm.flowCode || def.value.flowCode,
    flowName: newForm.flowName || def.value.flowName,
    category: newForm.category ?? def.value.category,
    formPath: newForm.formPath || def.value.formPath,
  };
});

async function handleClose() {
  await closeCurrentTab();
}

// 新建流程首次保存后后端才返回 id，同步到路由，刷新时仍能回到该定义
const appliedDefinitionId = ref<null | string>(definitionId);
function handleSaved(payload: { id: null | string }) {
  if (!payload.id || payload.id === appliedDefinitionId.value) return;
  appliedDefinitionId.value = payload.id;
  router.replace({ query: { ...route.query, definitionId: payload.id } });
}

function handleCreate() {
  if (!newForm.flowName.trim() || !newForm.flowCode.trim()) {
    window.message.warning('请填写流程名称与编码');
    return;
  }
  newConfirmed.value = true;
  newVisible.value = false;
}

function handleCancelCreate() {
  newVisible.value = false;
  handleClose();
}

onMounted(async () => {
  try {
    const data = definitionId
      ? await queryDefById(definitionId)
      : await queryDef();
    if (data && definitionId && data.isPublish === undefined) {
      const info = await workflowDefinitionInfo(definitionId);
      data.isPublish = info.isPublish;
    }
    def.value = data ?? null;
    categoryList.value = data?.categoryList ?? [];
    formPathList.value = data?.formPathList ?? [];
    if (!definitionId) {
      newForm.flowName = '';
      newForm.flowCode = '';
      newForm.model = 'MIMIC';
      newVisible.value = true;
      return;
    }
  } catch (error) {
    loadError.value =
      (error as { message?: string })?.message ?? '加载流程定义失败';
  } finally {
    loading.value = false;
  }
});
</script>

<template>
  <div class="h-full">
    <div v-if="loading" class="flex h-full items-center justify-center">
      <Spin tip="加载中" />
    </div>
    <Alert v-else-if="loadError" type="error" show-icon :message="loadError" />
    <div v-else-if="newVisible && !definitionId" class="flex h-full flex-col">
      <div class="flex flex-1 items-center justify-center">
        <Modal
          :open="newVisible"
          title="新建流程"
          ok-text="开始设计"
          cancel-text="返回列表"
          @cancel="handleCancelCreate"
          @ok="handleCreate"
        >
          <div class="flex flex-col gap-3 py-2">
            <div class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">流程名称</span>
              <Input
                v-model:value="newForm.flowName"
                placeholder="如 请假审批"
              />
            </div>
            <div class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">流程编码</span>
              <Input v-model:value="newForm.flowCode" placeholder="如 leave" />
            </div>
            <div class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">流程分类</span>
              <TreeSelect
                v-model:value="newForm.category"
                :tree-data="categoryList"
                :field-names="{
                  children: 'children',
                  label: 'name',
                  value: 'id',
                }"
                allow-clear
                placeholder="请选择流程分类"
                tree-default-expand-all
              />
            </div>
            <div class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">设计模型</span>
              <Select
                v-model:value="newForm.model"
                :options="[
                  { label: '仿钉钉（推荐）', value: 'MIMIC' },
                  { label: '经典画布', value: 'CLASSICS' },
                ]"
              />
            </div>
            <div class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">审批表单路径</span>
              <TreeSelect
                v-if="formPathList.length > 0"
                v-model:value="newForm.formPath"
                :tree-data="formPathList"
                :field-names="{
                  children: 'children',
                  label: 'name',
                  value: 'id',
                }"
                allow-clear
                placeholder="请选择表单路径"
                tree-default-expand-all
              />
              <div v-else class="flex flex-col gap-1">
                <Input
                  v-model:value="newForm.formPath"
                  placeholder="如 /workflow/leave"
                />
                <span class="text-muted-foreground text-xs">
                  表单库为空或在线表单未启用（S4），请直接填写业务页面路由路径；
                  前端需在 views/workflow/register.ts 的 flowComponentsMap 中登记同名 key。
                </span>
              </div>
            </div>
          </div>
        </Modal>
      </div>
    </div>
    <template v-else-if="previewMode">
      <div class="flex h-full flex-col">
        <header
          class="bg-card border-border flex shrink-0 items-center gap-2 border-b px-3 py-2"
        >
          <Button type="text" aria-label="返回" @click="handleClose">
            <template #icon><ArrowLeftOutlined /></template>
          </Button>
          <span class="text-sm font-semibold">{{
            def?.flowName || '流程预览'
          }}</span>
          <Tag color="green">只读预览</Tag>
          <div class="flex-1" />
        </header>
        <div class="min-h-0 flex-1 overflow-auto p-4">
          <template v-if="isMimic">
            <FlowPreviewList
              v-if="mimicPreview.document"
              :document="mimicPreview.document"
            />
            <Alert
              v-else
              type="error"
              show-icon
              message="流程结构不受支持"
              :description="mimicPreview.error"
            />
          </template>
          <DefinitionPreview v-else-if="def" :def="def" />
        </div>
      </div>
    </template>
    <MimicDesigner
      v-else-if="isMimic"
      :definition-id="definitionId"
      :initial="initialInfo"
      @close="handleClose"
      @saved="handleSaved"
    />
    <FlowDesigner
      v-else
      :definition-id="definitionId"
      :initial-def="initialClassicDef"
      @close="handleClose"
    />
  </div>
</template>
