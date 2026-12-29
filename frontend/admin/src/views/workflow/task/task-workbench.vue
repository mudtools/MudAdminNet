<!--
  任务工作台：待办/已办/抄送/我发起/流程监控 5 个任务页共用。
  - 左侧：流程名称搜索 + 高级筛选（申请人/分类/任务名/流程编码）+ 无限滚动卡片
  - 右侧：ApprovalPanel 按 panelType 渲染审批区
  - fetcher 变化（如流程监控切换待办/已办）自动重置筛选并重查
-->
<script setup lang="ts">
import type { PageQuery, PageResult } from '@/api/common';
import type { User } from '@/api/system/user/model';
import type { CategoryTree } from '@/api/workflow/category/model';
import type {
  BatchApproveResult,
  WorkflowListItem,
} from '@/api/workflow/task/model';

import type { ApprovalType } from '../components/type';

import {
  computed,
  h,
  onBeforeUnmount,
  onMounted,
  ref,
  useTemplateRef,
  watch,
} from 'vue';

import { categoryTree } from '@/api/workflow/category';
import { batchApprove, markCcRead } from '@/api/workflow/task';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { useTabs } from '@/hooks';
import { addFullName, getPopupContainer } from '@/utils';
import { FilterOutlined, RedoOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Empty,
  Form,
  FormItem,
  Input,
  InputSearch,
  Modal,
  Popover,
  Spin,
  Tooltip,
  TreeSelect,
} from 'antdv-next';
import { cloneDeep, debounce, uniqueId } from 'lodash-es';

import { ApprovalCard, ApprovalPanel, CopyComponent } from '../components';
import { bottomOffset } from './constant';

/** 分页取数函数：与各任务列表接口同形状（pageNum/pageSize + 筛选字段） */
type TaskPageFetcher = (
  params: PageQuery & Record<string, any>,
) => Promise<PageResult<WorkflowListItem>>;

type TaskItem = {
  active: boolean;
  /** 流程监控的待办/已办任务 id 可能重复，列表 key 统一用前端随机值 */
  rowKey: string;
} & WorkflowListItem;

const props = withDefaults(
  defineProps<{
    /** 列表取数（切换返回不同函数时自动重置并重查） */
    fetcher: TaskPageFetcher;
    /** 打开卡片时把未读抄送标记为已读（「我的抄送」专用） */
    markReadOnOpen?: boolean;
    /** 审批区类型 */
    panelType: ApprovalType;
    /** 审批区 reload 事件的处理方式 */
    reloadMode?: 'none' | 'refresh-tab' | 'reload';
    /** 是否展示「申请人」筛选 */
    showApplicant?: boolean;
    /** 是否展示「流程分类」筛选 */
    showCategory?: boolean;
  }>(),
  {
    showApplicant: true,
    showCategory: true,
    reloadMode: 'refresh-tab',
    markReadOnOpen: false,
  },
);

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const emptyImage = Empty.PRESENTED_IMAGE_SIMPLE;
const { refreshTab } = useTabs();
const { hasAccessByCodes } = useAccess();

const taskList = ref<TaskItem[]>([]);
const taskTotal = ref(0);
const page = ref(1);
const loading = ref(false);
const listError = ref('');
const categoryError = ref('');
const currentTask = ref<WorkflowListItem>();
const lastSelectKey = ref('');

const defaultFormData = {
  flowName: '',
  nodeName: '',
  flowCode: '',
  createByIds: [] as string[],
  category: null as null | string,
};
const formData = ref(cloneDeep(defaultFormData));

const isLoadComplete = computed(
  () => taskList.value.length === taskTotal.value,
);

const cardContainerRef = useTemplateRef('cardContainerRef');

// ── 批量审批（仅待办区 + 具备 workflow:task:batch 时开放；在线表单节点逐单办理） ──
const batchMode = ref(false);
const selectedIds = ref<string[]>([]);
const batchSubmitting = ref(false);
const canBatch = computed(
  () =>
    props.panelType === 'approve' && hasAccessByCodes(['workflow:task:batch']),
);

function toggleBatchMode() {
  batchMode.value = !batchMode.value;
  selectedIds.value = [];
}

function toggleSelect(item: TaskItem) {
  if (item.formCustom === 'Y') {
    return;
  }
  const index = selectedIds.value.indexOf(item.id);
  if (index >= 0) {
    selectedIds.value.splice(index, 1);
  } else {
    selectedIds.value.push(item.id);
  }
}

function showBatchResult(result: BatchApproveResult) {
  if (result.failures.length === 0) {
    window.message.success(
      t('pages.workflow.task.batchPassed', { count: result.successCount }),
    );
    return;
  }
  Modal.info({
    title: t('pages.workflow.task.batchResultTitle', {
      success: result.successCount,
      failed: result.failures.length,
    }),
    width: 520,
    content: h(
      'div',
      { class: 'max-h-[320px] overflow-y-auto' },
      result.failures.map((failure) =>
        h(
          'div',
          { class: 'py-1 text-[13px]' },
          `${failure.nodeName ?? failure.taskId}：${failure.reason}`,
        ),
      ),
    ),
  });
}

function submitBatch() {
  if (selectedIds.value.length === 0) {
    window.message.warning(t('pages.workflow.task.selectTasks'));
    return;
  }
  Modal.confirm({
    title: t('pages.workflow.task.batch'),
    content: t('pages.workflow.task.batchConfirm', {
      count: selectedIds.value.length,
    }),
    okText: t('pages.workflow.task.confirmPass'),
    cancelText: t('pages.common.cancel'),
    async onOk() {
      batchSubmitting.value = true;
      try {
        const result = await batchApprove({
          taskIds: selectedIds.value,
          message: t('pages.workflow.task.batchComment'),
        });
        selectedIds.value = [];
        refreshTab();
        showBatchResult(result);
      } catch (error) {
        window.message.error(t('pages.workflow.task.batchFailed'));
        throw error;
      } finally {
        batchSubmitting.value = false;
      }
    },
  });
}

function toItems(rows: WorkflowListItem[]): TaskItem[] {
  return rows.map((item) => ({ ...item, active: false, rowKey: uniqueId() }));
}

let reloadToken = 0;

async function reload(resetFields: boolean = false) {
  cardContainerRef.value?.scroll({ top: 0, behavior: 'auto' });

  const token = ++reloadToken;
  page.value = 1;
  currentTask.value = undefined;
  taskTotal.value = 0;
  taskList.value = [];
  listError.value = '';
  lastSelectKey.value = '';
  selectedIds.value = [];

  if (resetFields) {
    formData.value = cloneDeep(defaultFormData);
    selectedUserList.value = [];
  }

  loading.value = true;
  try {
    const resp = await props.fetcher({
      pageSize: 10,
      pageNum: page.value,
      ...formData.value,
    });
    if (token !== reloadToken) {
      return;
    }
    taskList.value = toItems(resp.rows);
    taskTotal.value = resp.total;
  } catch (error) {
    if (token === reloadToken) {
      listError.value =
        error instanceof Error
          ? error.message
          : t('pages.workflow.task.loadFailed');
    }
  } finally {
    if (token === reloadToken) {
      loading.value = false;
    }
  }

  if (taskList.value.length > 0) {
    const firstTask = taskList.value[0]!;
    currentTask.value = firstTask;
    handleCardClick(firstTask);
  }
}

onMounted(() => {
  void reload();
  void loadCategories();
});
watch(
  () => props.fetcher,
  () => reload(true),
);

async function loadNextPage() {
  if (loading.value || isLoadComplete.value) {
    return;
  }
  const token = reloadToken;
  loading.value = true;
  listError.value = '';
  try {
    const nextPage = page.value + 1;
    const resp = await props.fetcher({
      pageSize: 10,
      pageNum: nextPage,
      ...formData.value,
    });
    if (token !== reloadToken) {
      return;
    }
    page.value = nextPage;
    taskList.value.push(...toItems(resp.rows));
    taskTotal.value = resp.total;
  } catch (error) {
    if (token === reloadToken) {
      listError.value =
        error instanceof Error
          ? error.message
          : t('pages.workflow.task.loadMoreFailed');
    }
  } finally {
    if (token === reloadToken) {
      loading.value = false;
    }
  }
}

const handleScroll = debounce((e: Event) => {
  if (!e.target) {
    return;
  }
  const { scrollTop, clientHeight, scrollHeight } = e.target as HTMLElement;
  if (scrollTop + clientHeight >= scrollHeight - bottomOffset) {
    void loadNextPage();
  }
}, 200);

onBeforeUnmount(() => {
  handleScroll.cancel();
});

function retryList() {
  if (page.value > 1 && taskList.value.length > 0) {
    void loadNextPage();
  } else {
    void reload();
  }
}

function handleCardClick(item: TaskItem) {
  if (lastSelectKey.value === item.rowKey) {
    return;
  }
  currentTask.value = item;
  taskList.value.forEach((row) => {
    row.active = row.rowKey === item.rowKey;
  });
  lastSelectKey.value = item.rowKey;
  void markReadIfNeeded(item);
}

/** 「我的抄送」打开即已读：先本地消标，再用服务端结果兜底（失败下次再看） */
async function markReadIfNeeded(item: TaskItem) {
  if (!props.markReadOnOpen || !('ccUnread' in item) || !item.ccUnread) {
    return;
  }
  item.ccUnread = false;
  try {
    await markCcRead(item.id);
  } catch {
    item.ccUnread = true;
  }
}

function handlePanelReload() {
  if (props.reloadMode === 'reload') {
    void reload();
  } else if (props.reloadMode === 'refresh-tab') {
    refreshTab();
  }
}

const popoverOpen = ref(false);
const selectedUserList = ref<User[]>([]);
function handleFinish(userList: User[]) {
  popoverOpen.value = true;
  selectedUserList.value = userList;
  formData.value.createByIds = userList.map((item) => item.userId);
}

const treeData = ref<CategoryTree[]>([]);
async function loadCategories() {
  categoryError.value = '';
  try {
    const tree = await categoryTree();
    const normalizeIds = (nodes: CategoryTree[]): CategoryTree[] =>
      nodes.map((node) => ({
        ...node,
        id: String(node.id),
        children: Array.isArray(node.children)
          ? normalizeIds(node.children)
          : node.children,
      }));
    const normalized = normalizeIds(tree);
    addFullName(normalized, 'label', ' / ');
    treeData.value = normalized;
  } catch (error) {
    categoryError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.task.categoryLoadFailed');
  }
}
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full gap-3">
      <div
        class="bg-card relative flex h-full max-w-[320px] min-w-[320px] flex-col rounded-lg"
      >
        <div
          class="bg-card sticky top-0 left-0 z-100 w-full rounded-t-lg border-b-[1px] border-solid p-2"
        >
          <slot name="header" />
          <Alert
            v-if="categoryError"
            class="mx-1 mt-2"
            type="error"
            show-icon
            :message="categoryError"
          >
            <template #action>
              <Button size="small" @click="loadCategories">
                {{ $t('pages.workflow.task.retry') }}
              </Button>
            </template>
          </Alert>
          <div class="flex items-center gap-1">
            <InputSearch
              v-model:value="formData.flowName"
              :placeholder="$t('pages.workflow.task.searchPlaceholder')"
              @search="reload(false)"
            />
            <Tooltip
              v-if="canBatch"
              placement="top"
              :title="
                batchMode
                  ? $t('pages.workflow.task.exitBatch')
                  : $t('pages.workflow.task.batch')
              "
            >
              <a-button
                :type="batchMode ? 'primary' : 'default'"
                @click="toggleBatchMode"
              >
                {{
                  batchMode
                    ? $t('pages.workflow.task.exit')
                    : $t('pages.workflow.task.batchShort')
                }}
              </a-button>
            </Tooltip>
            <Tooltip placement="top" :title="$t('pages.common.reset')">
              <a-button @click="reload(true)"><RedoOutlined /></a-button>
            </Tooltip>
            <Popover
              v-model:open="popoverOpen"
              :get-popup-container="getPopupContainer"
              placement="rightTop"
              trigger="click"
            >
              <template #title>
                <div class="w-full border-b pb-[12px] text-[16px]">
                  {{ $t('pages.common.search') }}
                </div>
              </template>
              <template #content>
                <Form
                  :colon="false"
                  :label-col="{ span: 6 }"
                  :model="formData"
                  autocomplete="off"
                  class="w-[300px]"
                  @finish="() => reload(false)"
                >
                  <FormItem
                    v-if="showApplicant"
                    :label="$t('pages.workflow.task.applicant')"
                  >
                    <CopyComponent
                      v-model:user-list="selectedUserList"
                      @cancel="() => (popoverOpen = true)"
                      @finish="handleFinish"
                    />
                  </FormItem>
                  <FormItem
                    v-if="showCategory"
                    :label="$t('pages.workflow.category.title')"
                  >
                    <TreeSelect
                      v-model:value="formData.category"
                      :allow-clear="true"
                      :field-names="{ label: 'label', value: 'id' }"
                      :get-popup-container="getPopupContainer"
                      :tree-data="treeData"
                      :tree-default-expand-all="true"
                      :tree-line="{ showLeafIcon: false }"
                      :placeholder="$t('pages.workflow.task.pleaseSelect')"
                      tree-node-filter-prop="label"
                      tree-node-label-prop="fullName"
                    />
                  </FormItem>
                  <FormItem :label="$t('pages.workflow.task.nodeName')">
                    <Input
                      v-model:value="formData.nodeName"
                      :placeholder="$t('pages.workflow.task.inputPlaceholder')"
                    />
                  </FormItem>
                  <FormItem :label="$t('pages.workflow.task.flowCode')">
                    <Input
                      v-model:value="formData.flowCode"
                      :placeholder="$t('pages.workflow.task.inputPlaceholder')"
                    />
                  </FormItem>
                  <FormItem>
                    <div class="flex">
                      <a-button block html-type="submit" type="primary">
                        {{ $t('pages.common.search') }}
                      </a-button>
                      <a-button block class="ml-2" @click="reload(true)">
                        {{ $t('pages.common.reset') }}
                      </a-button>
                    </div>
                  </FormItem>
                </Form>
              </template>
              <a-button><FilterOutlined /></a-button>
            </Popover>
          </div>
        </div>
        <div
          ref="cardContainerRef"
          class="thin-scrollbar flex flex-1 flex-col gap-2 overflow-y-auto py-3"
          @scroll="handleScroll"
        >
          <Alert
            v-if="listError"
            type="error"
            show-icon
            :message="listError"
            class="mx-2 shrink-0"
          >
            <template #action>
              <Button size="small" @click="retryList">
                {{ $t('pages.workflow.task.retry') }}
              </Button>
            </template>
          </Alert>
          <template v-if="taskList.length > 0">
            <ApprovalCard
              v-for="item in taskList"
              :key="item.rowKey"
              :info="item"
              :select-disabled="item.formCustom === 'Y'"
              :selectable="batchMode"
              :selected="selectedIds.includes(item.id)"
              class="mx-2"
              @click="handleCardClick(item)"
              @toggle="toggleSelect(item)"
            />
          </template>
          <Empty
            v-else-if="!listError"
            :image="emptyImage"
            :description="$t('pages.workflow.task.empty')"
          />
          <div
            v-if="isLoadComplete && taskList.length > 0"
            class="flex items-center justify-center text-[14px] opacity-50"
          >
            {{ $t('pages.workflow.task.noMore') }}
          </div>
          <div
            v-if="loading"
            class="absolute top-0 left-0 flex h-full w-full items-center justify-center bg-[rgba(0,0,0,0.1)]"
          >
            <Spin :description="$t('pages.workflow.task.loading')" />
          </div>
        </div>
        <div
          class="bg-card sticky bottom-0 w-full rounded-b-lg border-t-[1px] py-2"
        >
          <div v-if="batchMode" class="flex items-center justify-between px-2">
            <span class="text-[13px]">
              {{
                $t('pages.workflow.task.selectedCount', {
                  count: selectedIds.length,
                })
              }}
            </span>
            <div class="flex items-center gap-2">
              <a-button size="small" @click="selectedIds = []">
                {{ $t('pages.common.clear') }}
              </a-button>
              <a-button
                :disabled="selectedIds.length === 0"
                :loading="batchSubmitting"
                size="small"
                type="primary"
                @click="submitBatch"
              >
                {{ $t('pages.workflow.task.batchPass') }}
              </a-button>
            </div>
          </div>
          <div v-else class="flex items-center justify-center">
            {{ $t('pages.workflow.task.totalRecords', { count: taskTotal }) }}
          </div>
        </div>
      </div>
      <ApprovalPanel
        :task="currentTask"
        :type="panelType"
        @reload="handlePanelReload"
      />
    </div>
  </Page>
</template>

<style scoped>
.thin-scrollbar::-webkit-scrollbar,
:deep(.ant-card-body)::-webkit-scrollbar {
  width: 5px;
}
</style>
