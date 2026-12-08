<script setup lang="ts">
import type { User } from '@/api';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, nextTick, ref, useTemplateRef, watch } from 'vue';

import { userList } from '@/api/system/user';
import { useVbenModal, VbenAvatar } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import DeptTree from '@/views/system/user/dept-tree.vue';
import { CloseOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Empty, Input, Popconfirm, Select, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

defineOptions({
  name: 'UserSelectModal',
  inheritAttrs: false,
});

const props = withDefaults(
  defineProps<{
    /**
     * 允许选择的人员ID，会作为 userIds 参数拼接在 userlist 接口上
     */
    allowUserIds?: string;
    /**
     * 弹窗标题（转办/委托/减签等场景体现操作上下文）
     */
    modalTitle?: string;
    mode?: 'multiple' | 'single';
  }>(),
  {
    allowUserIds: '',
    mode: 'multiple',
    modalTitle: '',
  },
);

const emit = defineEmits<{
  /**
   * 取消（未确认就关闭弹窗）
   */
  cancel: [];
  /**
   * 选择完成的事件
   */
  finish: [User[]];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const statusOptions = [
  {
    label: t('pages.workflow.components.userSelectModal.statusNormal'),
    value: '0',
  },
  {
    label: t('pages.workflow.components.userSelectModal.statusDisabled'),
    value: '1',
  },
];

/**
 * 已选人员：右侧列表与最终提交的唯一数据源。
 * 左侧表格的勾选状态由它派生，避免依赖 vxe 的跨页缓存导致左右不一致。
 */
const selectedUsers = ref<User[]>([]);

/** 部门树选中项（单选；清空表示全部部门） */
const selectDeptId = ref<string[]>([]);

/** 候选人查询条件 */
const keyword = ref('');
const status = ref<string | undefined>('0');

/** 是否由「确定」触发关闭，决定 onClosed 是否派发 cancel */
let confirmed = false;

const [BasicModal, modalApi] = useVbenModal({
  title:
    props.modalTitle ||
    t('pages.workflow.components.userSelectModal.defaultTitle'),
  width: 'min(1120px, 94vw)',
  fullscreenButton: false,
  onOpenChange(isOpen) {
    if (isOpen) {
      resetState();
    }
  },
  onClosed: () => {
    // 确认关闭时不再派发 cancel，避免使用方「先 finish 后 cancel」误清空刚提交的数据
    if (!confirmed) {
      emit('cancel');
    }
    confirmed = false;
  },
  onConfirm: handleSubmit,
});

const gridOptions = withDefaultVxeGridOptions<User>({
  checkboxConfig: {
    // 翻页时保留选中状态
    reserve: true,
    // 点击行选中
    trigger: 'row',
  },
  radioConfig: {
    trigger: 'row',
    strict: true,
  },
  columns: [
    {
      type: props.mode === 'single' ? 'radio' : 'checkbox',
      width: 56,
      resizable: false,
    },
    {
      field: 'userName',
      title: t('pages.workflow.components.userSelectModal.userColumn'),
      align: 'left',
      headerAlign: 'left',
      minWidth: 200,
      resizable: false,
      slots: {
        default: 'user',
      },
    },
  ],
  height: 'auto',
  pagerConfig: {
    // 与全局分页交互保持一致：额外显示总页数与「前往 N 页」跳转
    layouts: [
      'PrevPage',
      'Number',
      'NextPage',
      'Sizes',
      'Total',
      'PageCount',
      'FullJump',
    ],
  },
  proxyConfig: {
    ajax: {
      query: async ({ page }) => {
        // 查询条件全部来自组件状态，不再依赖 vxe 表单值回退
        const params: Record<string, any> = {
          pageNum: page.currentPage,
          pageSize: page.pageSize,
        };
        const deptId = selectDeptId.value[0];
        if (deptId) {
          params.deptId = deptId;
        }
        const searchKeyword = keyword.value.trim();
        if (searchKeyword) {
          params.keyword = searchKeyword;
        }
        if (status.value) {
          params.status = status.value;
        }
        if (props.allowUserIds) {
          params.userIds = props.allowUserIds;
        }

        return await userList(params);
      },
      // 数据渲染完成后按「已选人员」回填左侧勾选，翻页/搜索都不会丢状态
      querySuccess: () => {
        nextTick(() => syncPageSelection());
      },
    },
  },
  rowConfig: {
    keyField: 'userId',
  },
  toolbarConfig: {
    enabled: false,
  },
  showOverflow: false,
});

const gridEvents: VxeGridListeners = {
  checkboxChange: handleCheckboxChange,
  checkboxAll: handleCheckboxAll,
  radioChange: handleRadioChange,
};

const tableRef = useTemplateRef<VxeGridInstance<User>>('tableRef');

// 单选模式下未选人时禁用「确定」
watch(
  () => [props.mode, selectedUsers.value.length] as const,
  () => {
    modalApi.setState({
      confirmDisabled:
        props.mode === 'single' && selectedUsers.value.length === 0,
    });
  },
  { immediate: true },
);

/**
 * 打开时重置：恢复父级回显、清空筛选与残留勾选，避免上一次会话串味
 */
function resetState() {
  const { userList: initial = [] } = modalApi.getData<{ userList?: User[] }>();
  const seen = new Set<string>();
  selectedUsers.value = (initial ?? []).filter((user) => {
    if (!user?.userId) {
      return false;
    }
    const key = String(user.userId);
    if (seen.has(key)) {
      return false;
    }
    seen.add(key);
    return true;
  });

  selectDeptId.value = [];
  keyword.value = '';
  status.value = '0';

  // 弹窗内容可能被缓存，打开时再清一次 vxe 的勾选缓存
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
  tableRef.value?.clearRadioRow();
}

/** 按已选人员同步当前页的勾选状态 */
function syncPageSelection() {
  const grid = tableRef.value;
  if (!grid) {
    return;
  }
  const rows = (grid.getData() ?? []) as User[];
  const selectedIds = new Set(selectedUsers.value.map((u) => String(u.userId)));

  if (props.mode === 'single') {
    const current = rows.find((row) => selectedIds.has(String(row.userId)));
    if (current) {
      grid.setRadioRow(current);
    } else {
      grid.clearRadioRow();
    }
    return;
  }

  const checked = rows.filter((row) => selectedIds.has(String(row.userId)));
  const unchecked = rows.filter((row) => !selectedIds.has(String(row.userId)));
  if (checked.length > 0) {
    grid.setCheckboxRow(checked, true);
  }
  if (unchecked.length > 0) {
    grid.setCheckboxRow(unchecked, false);
  }
}

function addUsers(users: User[]) {
  const map = new Map(
    selectedUsers.value.map((user) => [String(user.userId), user]),
  );
  users.forEach((user) => {
    if (user?.userId) {
      map.set(String(user.userId), user);
    }
  });
  selectedUsers.value = [...map.values()];
}

function removeUsers(userIds: string[]) {
  const ids = new Set(userIds);
  selectedUsers.value = selectedUsers.value.filter(
    (user) => !ids.has(String(user.userId)),
  );
}

function handleCheckboxChange({ row, checked }: any) {
  if (props.mode !== 'multiple' || !row) {
    return;
  }
  if (checked) {
    addUsers([row]);
  } else {
    removeUsers([String(row.userId)]);
  }
}

function handleCheckboxAll({ records, checked }: any) {
  if (props.mode !== 'multiple') {
    return;
  }
  if (checked) {
    addUsers(records ?? []);
  } else {
    removeUsers((records ?? []).map((row: User) => String(row.userId)));
  }
}

function handleRadioChange({ row, selected }: any) {
  if (props.mode !== 'single') {
    return;
  }
  selectedUsers.value = selected && row ? [row] : [];
}

/** 右侧移除单个人员：按 userId 处理，不受当前页码/对象引用影响 */
function handleRemove(user: User) {
  removeUsers([String(user.userId)]);
  const row = tableRef.value
    ?.getData()
    ?.find((item) => String(item.userId) === String(user.userId));
  if (!row) {
    return;
  }
  if (props.mode === 'single') {
    tableRef.value?.clearRadioRow();
  } else {
    tableRef.value?.setCheckboxRow(row, false);
  }
}

function handleClear() {
  selectedUsers.value = [];
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
  tableRef.value?.clearRadioRow();
}

/** 查询/翻页统一由 vxe 代理触发，这里只需重置到第一页并复用组件状态 */
async function reload() {
  await tableRef.value?.commitProxy('reload');
}

function handleReset() {
  keyword.value = '';
  status.value = '0';
  selectDeptId.value = [];
  reload();
}

function handleSubmit() {
  if (props.mode === 'single' && selectedUsers.value.length === 0) {
    window.message.warning(
      t('pages.workflow.components.userSelectModal.selectOneRequired'),
    );
    return;
  }
  confirmed = true;
  emit('finish', [...selectedUsers.value]);
  modalApi.close();
}
</script>

<template>
  <BasicModal>
    <div class="user-select">
      <DeptTree
        v-model:select-dept-id="selectDeptId"
        class="user-select__dept"
        @reload="reload"
        @select="reload"
      />

      <div class="user-select__candidate">
        <div class="mb-3 flex shrink-0 items-center gap-2">
          <Input
            v-model:value="keyword"
            allow-clear
            class="min-w-0 flex-1"
            :placeholder="
              $t('pages.workflow.components.userSelectModal.keywordPlaceholder')
            "
            @press-enter="reload"
          />
          <Select
            v-model:value="status"
            :options="statusOptions"
            allow-clear
            class="w-[112px] shrink-0"
            :placeholder="
              $t('pages.workflow.components.userSelectModal.allStatus')
            "
          />
          <Button type="primary" @click="reload">
            {{ $t('pages.workflow.components.common.query') }}
          </Button>
          <Button @click="handleReset">{{ $t('pages.common.reset') }}</Button>
        </div>
        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
          >
            <template #user="{ row }">
              <div class="flex min-w-0 items-center gap-2">
                <VbenAvatar
                  :alt="row.nickName"
                  :src="row.avatar ?? ''"
                  :class="{ 'bg-primary': !row.avatar }"
                  class="size-[32px] shrink-0 rounded-full text-white"
                />
                <div class="flex min-w-0 flex-1 flex-col text-[12px]">
                  <div class="flex min-w-0 items-center gap-1">
                    <span class="truncate">{{ row.nickName }}</span>
                    <Tag
                      v-if="row.status !== '0'"
                      :bordered="false"
                      color="error"
                    >
                      {{
                        $t(
                          'pages.workflow.components.userSelectModal.statusDisabled',
                        )
                      }}
                    </Tag>
                  </div>
                  <div class="w-full truncate opacity-50">
                    {{ row.userName
                    }}<span v-if="row.phoneNumber">
                      · {{ row.phoneNumber }}</span
                    >
                  </div>
                </div>
              </div>
            </template>
            <template #empty>
              <Empty
                :image="Empty.PRESENTED_IMAGE_SIMPLE"
                :description="
                  $t('pages.workflow.components.userSelectModal.noMatchedUsers')
                "
              />
            </template>
          </VxeGrid>
        </div>
      </div>

      <div class="user-select__selected">
        <div class="user-select__selected-header">
          <div class="flex items-center gap-1.5 text-sm font-medium">
            <span>
              {{
                $t('pages.workflow.components.userSelectModal.selectedUsers')
              }}
            </span>
            <span class="user-select__count">{{ selectedUsers.length }}</span>
          </div>
          <Popconfirm
            v-if="selectedUsers.length > 0"
            :title="
              $t('pages.workflow.components.userSelectModal.clearConfirm')
            "
            :ok-text="$t('pages.common.clear')"
            :cancel-text="$t('pages.common.cancel')"
            @confirm="handleClear"
          >
            <Button type="link" size="small" danger>
              {{ $t('pages.common.clear') }}
            </Button>
          </Popconfirm>
        </div>
        <div class="min-h-0 flex-1 overflow-y-auto p-2">
          <template v-if="selectedUsers.length > 0">
            <div
              v-for="user in selectedUsers"
              :key="user.userId"
              class="user-select__item"
            >
              <VbenAvatar
                :alt="user.nickName"
                :src="user.avatar ?? ''"
                :class="{ 'bg-primary': !user.avatar }"
                class="size-[32px] shrink-0 rounded-full text-white"
              />
              <div class="min-w-0 flex-1">
                <div class="truncate text-[13px]">{{ user.nickName }}</div>
                <div class="truncate text-[12px] opacity-50">
                  {{ user.userName }}
                </div>
              </div>
              <Button
                :icon="h(CloseOutlined)"
                size="small"
                :title="$t('pages.workflow.components.userSelectModal.remove')"
                type="text"
                @click="handleRemove(user)"
              />
            </div>
          </template>
          <Empty
            v-else
            :image="Empty.PRESENTED_IMAGE_SIMPLE"
            class="mt-16"
            :description="
              $t('pages.workflow.components.userSelectModal.noSelectedUsers')
            "
          />
        </div>
      </div>
    </div>
  </BasicModal>
</template>

<style scoped>
.user-select {
  display: flex;
  gap: 12px;
  height: clamp(420px, calc(70vh - 140px), 560px);
}

/* 部门树作为弹性子项直接拉伸，保持与左右两栏等高 */
.user-select__dept {
  flex: none;
  width: 228px;
  min-height: 0;
}

.user-select__candidate {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-width: 0;
}

.user-select__selected {
  display: flex;
  flex: none;
  flex-direction: column;
  width: 288px;
  overflow: hidden;
  background: var(--ant-color-bg-container);
  border: 1px solid var(--ant-color-border-secondary);
  border-radius: var(--ant-border-radius-lg);
}

.user-select__selected-header {
  display: flex;
  flex: none;
  align-items: center;
  justify-content: space-between;
  padding: 10px 12px;
  border-bottom: 1px solid var(--ant-color-border-secondary);
}

.user-select__count {
  min-width: 20px;
  padding: 0 6px;
  font-size: 12px;
  line-height: 18px;
  color: var(--ant-color-primary);
  text-align: center;
  background: var(--ant-color-primary-bg);
  border-radius: 9px;
}

.user-select__item {
  display: flex;
  gap: 8px;
  align-items: center;
  padding: 6px 8px;
  border-radius: var(--ant-border-radius);
}

.user-select__item:hover {
  background: var(--ant-color-fill-tertiary);
}

:deep(.vxe-body--row) {
  cursor: pointer;
}
</style>
