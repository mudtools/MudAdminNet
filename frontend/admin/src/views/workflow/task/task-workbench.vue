<!--
  任务工作台：待办/已办/抄送/我发起/流程监控 5 个任务页共用。
  - 左侧：流程名称搜索 + 高级筛选（申请人/分类/任务名/流程编码）+ 无限滚动卡片
  - 右侧：ApprovalPanel 按 panelType 渲染审批区
  - fetcher 变化（如流程监控切换待办/已办）自动重置筛选并重查
-->
<script setup lang="ts">
import type { PageQuery, PageResult } from '@/api/common';
import type { User } from '@/api/system/user/model';
import type { TaskInfo } from '@/api/workflow/task/model';

import type { ApprovalType } from '../components/type';

import { computed, onMounted, ref, useTemplateRef, watch } from 'vue';

import { categoryTree } from '@/api/workflow/category';
import { markCcRead } from '@/api/workflow/task';
import { Page } from '@/components';
import { useTabs } from '@/hooks';
import { addFullName, getPopupContainer } from '@/utils';
import { FilterOutlined, RedoOutlined } from '@antdv-next/icons';
import {
  Empty,
  Form,
  FormItem,
  Input,
  InputSearch,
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
) => Promise<PageResult<TaskInfo>>;

interface TaskItem extends TaskInfo {
  active: boolean;
  /** 流程监控的待办/已办任务 id 可能重复，列表 key 统一用前端随机值 */
  rowKey: string;
}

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

const emptyImage = Empty.PRESENTED_IMAGE_SIMPLE;
const { refreshTab } = useTabs();

const taskList = ref<TaskItem[]>([]);
const taskTotal = ref(0);
const page = ref(1);
const loading = ref(false);
const currentTask = ref<TaskInfo>();
const lastSelectKey = ref('');

const defaultFormData = {
  flowName: '',
  nodeName: '',
  flowCode: '',
  createByIds: [] as string[],
  category: null as null | number,
};
const formData = ref(cloneDeep(defaultFormData));

const isLoadComplete = computed(
  () => taskList.value.length === taskTotal.value,
);

const cardContainerRef = useTemplateRef('cardContainerRef');

function toItems(rows: TaskInfo[]): TaskItem[] {
  return rows.map((item) => ({ ...item, active: false, rowKey: uniqueId() }));
}

let reloadToken = 0;

async function reload(resetFields: boolean = false) {
  cardContainerRef.value?.scroll({ top: 0, behavior: 'auto' });

  const token = ++reloadToken;
  page.value = 1;
  currentTask.value = undefined;
  taskTotal.value = 0;
  lastSelectKey.value = '';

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

onMounted(() => reload());
watch(
  () => props.fetcher,
  () => reload(true),
);

const handleScroll = debounce(async (e: Event) => {
  if (!e.target) {
    return;
  }
  const { scrollTop, clientHeight, scrollHeight } = e.target as HTMLElement;
  const isBottom = scrollTop + clientHeight >= scrollHeight - bottomOffset;
  if (isBottom && !isLoadComplete.value && !loading.value) {
    const token = reloadToken;
    loading.value = true;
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
    } finally {
      if (token === reloadToken) {
        loading.value = false;
      }
    }
  }
}, 200);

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
  if (!props.markReadOnOpen || !item.ccUnread) {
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

const treeData = ref<any[]>([]);
onMounted(async () => {
  const tree = await categoryTree();
  addFullName(tree, 'label', ' / ');
  treeData.value = tree;
});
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
          <div class="flex items-center gap-1">
            <InputSearch
              v-model:value="formData.flowName"
              placeholder="流程名称搜索"
              @search="reload(false)"
            />
            <Tooltip placement="top" title="重置">
              <a-button @click="reload(true)"><RedoOutlined /></a-button>
            </Tooltip>
            <Popover
              v-model:open="popoverOpen"
              :get-popup-container="getPopupContainer"
              placement="rightTop"
              trigger="click"
            >
              <template #title>
                <div class="w-full border-b pb-[12px] text-[16px]">搜索</div>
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
                  <FormItem v-if="showApplicant" label="申请人">
                    <CopyComponent
                      v-model:user-list="selectedUserList"
                      @cancel="() => (popoverOpen = true)"
                      @finish="handleFinish"
                    />
                  </FormItem>
                  <FormItem v-if="showCategory" label="流程分类">
                    <TreeSelect
                      v-model:value="formData.category"
                      :allow-clear="true"
                      :field-names="{ label: 'label', value: 'id' }"
                      :get-popup-container="getPopupContainer"
                      :tree-data="treeData"
                      :tree-default-expand-all="true"
                      :tree-line="{ showLeafIcon: false }"
                      placeholder="请选择"
                      tree-node-filter-prop="label"
                      tree-node-label-prop="fullName"
                    />
                  </FormItem>
                  <FormItem label="任务名称">
                    <Input
                      v-model:value="formData.nodeName"
                      placeholder="请输入"
                    />
                  </FormItem>
                  <FormItem label="流程编码">
                    <Input
                      v-model:value="formData.flowCode"
                      placeholder="请输入"
                    />
                  </FormItem>
                  <FormItem>
                    <div class="flex">
                      <a-button block html-type="submit" type="primary">
                        搜索
                      </a-button>
                      <a-button block class="ml-2" @click="reload(true)">
                        重置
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
          <template v-if="taskList.length > 0">
            <ApprovalCard
              v-for="item in taskList"
              :key="item.rowKey"
              :info="item"
              class="mx-2"
              @click="handleCardClick(item)"
            />
          </template>
          <Empty v-else :image="emptyImage" />
          <div
            v-if="isLoadComplete && taskList.length > 0"
            class="flex items-center justify-center text-[14px] opacity-50"
          >
            没有更多数据了
          </div>
          <div
            v-if="loading"
            class="absolute top-0 left-0 flex h-full w-full items-center justify-center bg-[rgba(0,0,0,0.1)]"
          >
            <Spin description="加载中..." />
          </div>
        </div>
        <div
          class="bg-card sticky bottom-0 w-full rounded-b-lg border-t-[1px] py-2"
        >
          <div class="flex items-center justify-center">
            共 {{ taskTotal }} 条记录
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
