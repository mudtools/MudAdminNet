<script setup lang="ts">
import type { DefJson, TreeVo } from '@/api/workflow/designer/model';

import { computed, onMounted, reactive, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import {
  workflowDefinitionAdd,
  workflowDefinitionInfo,
} from '@/api/workflow/definition';
import { queryDef, queryDefById } from '@/api/workflow/designer';
import { useTabs } from '@/hooks';
import { ArrowLeftOutlined } from '@antdv-next/icons';
import { Alert, Button, Input, Modal, Spin, Tag, TreeSelect } from 'antdv-next';

import SimulateDrawer from '../components/designer/mimic/components/SimulateDrawer.vue';
import MimicDesigner from '../components/designer/mimic/MimicDesigner.vue';
import {
  FlowParseError,
  parseDefinition,
} from '../components/designer/mimic/model/parse';
import FlowPreviewList from '../components/designer/mimic/preview/FlowPreviewList.vue';

defineOptions({ name: 'WorkflowProcessDefinitionDesign' });

const route = useRoute();
const router = useRouter();
const { closeCurrentTab } = useTabs();

const definitionId = ref<null | string>(
  (route.query.definitionId as string) || null,
);

const loading = ref(true);
const loadError = ref('');
const def = ref<DefJson | null>(null);
const simulateOpen = ref(false);
const categoryList = ref<TreeVo[]>([]);
const formPathList = ref<TreeVo[]>([]);
const newVisible = ref(false);

const newForm = reactive({
  category: undefined as string | undefined,
  flowCode: '',
  flowName: '',
  formPath: '',
});

const previewMode = computed(
  () =>
    Boolean(definitionId.value) &&
    def.value?.isPublish !== undefined &&
    def.value.isPublish !== 0,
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

async function handleClose() {
  await closeCurrentTab();
}

// 新建/复制流程后切换到新的定义 id，MimicDesigner 通过 key 重新挂载
function handleSaved(payload: { id: null | string }) {
  if (!payload.id || payload.id === definitionId.value) return;
  definitionId.value = payload.id;
  router.replace({ query: { ...route.query, definitionId: payload.id } });
}

async function handleCreate() {
  if (!newForm.flowName.trim() || !newForm.flowCode.trim()) {
    window.message.warning('请填写流程名称与编码');
    return;
  }
  try {
    const id = await workflowDefinitionAdd({
      category: newForm.category,
      flowCode: newForm.flowCode,
      flowName: newForm.flowName,
      formPath: newForm.formPath,
    });
    newVisible.value = false;
    if (id) {
      definitionId.value = String(id);
      def.value = null;
      router.replace({
        query: { ...route.query, definitionId: String(id) },
      });
      return;
    }
    window.message.warning('流程已创建，请返回列表打开未发布流程进入设计器');
    handleClose();
  } catch (error) {
    window.message.error(
      (error as { message?: string })?.message ?? '创建流程失败',
    );
  }
}

function handleCancelCreate() {
  newVisible.value = false;
  handleClose();
}

async function loadDefinition() {
  loading.value = true;
  loadError.value = '';
  try {
    const id = definitionId.value;
    const data = id ? await queryDefById(id) : await queryDef();
    if (data && id && data.isPublish === undefined) {
      const info = await workflowDefinitionInfo(id);
      data.isPublish = info.isPublish;
    }
    def.value = data ?? null;
    categoryList.value = data?.categoryList ?? [];
    formPathList.value = data?.formPathList ?? [];
    if (!id) {
      newForm.flowName = '';
      newForm.flowCode = '';
      newVisible.value = true;
    }
  } catch (error) {
    loadError.value =
      (error as { message?: string })?.message ?? '加载流程定义失败';
  } finally {
    loading.value = false;
  }
}

async function handleOpenVersion(id: string) {
  if (!id || id === definitionId.value) return;
  definitionId.value = id;
  def.value = null;
  await router.replace({ query: { ...route.query, definitionId: id } });
  await loadDefinition();
}

watch(
  () => route.query.definitionId,
  (value) => {
    const next = (value as string) || null;
    if (!next || next === definitionId.value) return;
    definitionId.value = next;
    def.value = null;
    void loadDefinition();
  },
);

onMounted(loadDefinition);
</script>

<template>
  <div class="workflow-design-page">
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
                  表单库暂无已发布表单；可先到「工作流 →
                  表单库」创建并发布在线表单，
                  或直接填写业务页面路由路径；前端需在
                  views/workflow/register.ts 的 flowComponentsMap 中登记同名
                  key。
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
          <Button size="small" @click="simulateOpen = true">模拟运行</Button>
        </header>
        <div class="min-h-0 flex-1 overflow-auto p-4">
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
        </div>
      </div>
    </template>
    <MimicDesigner
      v-else
      :key="definitionId || 'new'"
      :definition-id="definitionId"
      :initial="initialInfo"
      @close="handleClose"
      @open-version="handleOpenVersion"
      @saved="handleSaved"
    />
    <SimulateDrawer
      v-model:open="simulateOpen"
      :definition-id="definitionId"
      :document="mimicPreview.document"
    />
  </div>
</template>

<style scoped>
/*
 * 布局内容区（main）高度由内容撑开，页面 h-full 无法获得确定高度，
 * 会让设计器三栏一起被页面滚动。这里按固定头部 tabbar 高度锁定视口剩余高度，
 * 使左大纲 / 中画布 / 右属性面板各自在内部滚动。
 */
.workflow-design-page {
  height: calc(100vh - var(--vben-header-height, 0px));
  overflow: hidden;
}
</style>
