<!-- 表单库左侧分类树：筛选（含后代）+ 分类增删改 -->
<script setup lang="ts">
import type {
  FlowFormCategoryBo,
  FlowFormCategoryTreeVo,
} from '@/api/workflow/form/model';
import type { Key } from 'antdv-next/dist/table/interface';

import { computed, onMounted, reactive, ref, watch } from 'vue';

import {
  flowFormCategoryAdd,
  flowFormCategoryRemove,
  flowFormCategoryTree,
  flowFormCategoryUpdate,
} from '@/api/workflow/form';
import {
  AppstoreOutlined,
  FileTextOutlined,
  FolderOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
  Modal,
  Skeleton,
  Tree,
  TreeSelect,
} from 'antdv-next';

import { collectTreeKeys, filterTreeByKeyword } from '../utils/filter-tree';

const emit = defineEmits<{
  /** 分类增删改后通知列表刷新 */
  changed: [];
  /** 选中分类（undefined 表示全部） */
  select: [categoryId?: string];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

/** 树根节点（全部表单）使用 0，业务分类 ID 从雪花/自增分配不会为 0 */
const ALL_KEY = '0';

const loading = ref(true);
const categories = ref<FlowFormCategoryTreeVo[]>([]);
/** 树选中键：根节点 0 表示不筛选 */
const selectedKeys = ref<Key[]>([ALL_KEY]);
/** 分类搜索关键字：本地过滤，空关键字展示全量 */
const searchValue = ref('');
/** 展开键：搜索时自动展开全部命中结果 */
const expandedKeys = ref<Key[]>([ALL_KEY]);

const filteredCategories = computed(() =>
  filterTreeByKeyword(categories.value, searchValue.value),
);

const treeData = computed<FlowFormCategoryTreeVo[]>(() => {
  // 搜索无命中时整棵树为空，由模板展示空态，避免误点「全部表单」清掉搜索
  if (searchValue.value.trim() && filteredCategories.value.length === 0) {
    return [];
  }
  return [
    {
      id: ALL_KEY,
      parentId: '',
      label: t('pages.workflow.form.allForms'),
      weight: 0,
      children: filteredCategories.value,
    },
  ];
});

watch(
  treeData,
  () => {
    expandedKeys.value = collectTreeKeys(treeData.value);
  },
  { immediate: true },
);

function hasChildren(children?: unknown[]) {
  return Array.isArray(children) && children.length > 0;
}

/** 「全部表单」用应用图标，分类用文件夹、叶子用文件，和流程分类树保持一致 */
function nodeIcon(id: string, children?: unknown[]) {
  if (id === ALL_KEY) {
    return AppstoreOutlined;
  }
  return hasChildren(children) ? FolderOutlined : FileTextOutlined;
}

const selectedCategory = computed(() => {
  const key = String(selectedKeys.value[0] ?? '');
  if (!key || key === ALL_KEY) {
    return undefined;
  }
  return findCategory(categories.value, key);
});

function findCategory(
  nodes: FlowFormCategoryTreeVo[],
  id: string,
): FlowFormCategoryTreeVo | undefined {
  for (const node of nodes) {
    if (node.id === id) {
      return node;
    }
    const hit = node.children && findCategory(node.children, id);
    if (hit) {
      return hit;
    }
  }
  return undefined;
}

let loadSeq = 0;

async function load() {
  const seq = ++loadSeq;
  loading.value = true;
  try {
    const result = await flowFormCategoryTree();
    if (seq !== loadSeq) {
      return;
    }
    categories.value = result;
  } catch (error) {
    if (seq === loadSeq) {
      window.message.error(
        error instanceof Error
          ? error.message
          : t('pages.workflow.form.categoryLoadFailed'),
      );
    }
  } finally {
    if (seq === loadSeq) {
      loading.value = false;
    }
  }
}

function handleSelect(keys: Key[]) {
  const key = String(keys[0] ?? '');
  // Tree 允许取消选中，取消即回到全部
  const next = key || ALL_KEY;
  selectedKeys.value = [next];
  emit('select', next === ALL_KEY ? undefined : next);
}

/* ---------------- 分类增删改 ---------------- */
const modalOpen = ref(false);
const saving = ref(false);
const editingId = ref<null | string>(null);
const formModel = reactive<FlowFormCategoryBo>({
  categoryId: null,
  parentId: '0',
  categoryName: '',
  orderNum: 0,
});

function openCreate(parentId = '0') {
  editingId.value = null;
  Object.assign(formModel, {
    categoryId: null,
    parentId,
    categoryName: '',
    orderNum: 0,
  });
  modalOpen.value = true;
}

function openEdit() {
  const current = selectedCategory.value;
  if (!current) {
    return;
  }
  editingId.value = current.id;
  Object.assign(formModel, {
    categoryId: current.id,
    parentId: current.parentId,
    categoryName: current.label,
    orderNum: current.weight,
  });
  modalOpen.value = true;
}

/** 顶级分类不允许改父级（与后端同口径），编辑时锁定上级选择 */
const parentSelectDisabled = computed(
  () => !!editingId.value && formModel.parentId === ALL_KEY,
);

/** 编辑时从上级候选中剔除自己及子树（后端同口径拒绝选择下级） */
function pruneSelf(nodes: FlowFormCategoryTreeVo[]): FlowFormCategoryTreeVo[] {
  return nodes
    .filter((node) => node.id !== editingId.value)
    .map((node) => ({
      ...node,
      children: node.children ? pruneSelf(node.children) : undefined,
    }));
}

/**
 * 上级候选项：0 用虚拟根节点“顶级分类”呈现，
 * 否则 TreeSelect 找不到 value=0 的节点，会直接把原始值 0 显示在输入框里。
 */
const parentOptions = computed<FlowFormCategoryTreeVo[]>(() => {
  const nodes = editingId.value
    ? pruneSelf(categories.value)
    : categories.value;
  // 编辑子级时后端不支持改为顶级分类（会报“父级表单分类不存在”），不提供根选项
  if (editingId.value && formModel.parentId !== ALL_KEY) {
    return nodes;
  }
  return [
    {
      id: ALL_KEY,
      parentId: '',
      label: t('pages.workflow.form.topCategory'),
      weight: 0,
      children: nodes,
    },
  ];
});

async function submit() {
  if (!formModel.categoryName?.trim()) {
    message.warning(t('pages.workflow.form.categoryNameRequired'));
    return;
  }
  saving.value = true;
  try {
    const payload: FlowFormCategoryBo = {
      ...formModel,
      categoryName: formModel.categoryName.trim(),
    };
    if (editingId.value) {
      await flowFormCategoryUpdate({ ...payload, categoryId: editingId.value });
      message.success(t('pages.workflow.form.updateSuccess'));
    } else {
      await flowFormCategoryAdd(payload);
      message.success(t('pages.workflow.form.createSuccess'));
    }
    modalOpen.value = false;
    await load();
    emit('changed');
  } catch (error) {
    window.message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.form.categorySaveFailed'),
    );
  } finally {
    saving.value = false;
  }
}

function handleDelete() {
  const current = selectedCategory.value;
  if (!current) {
    return;
  }
  Modal.confirm({
    title: t('pages.workflow.form.deleteCategoryConfirm'),
    content: t('pages.workflow.form.deleteCategoryContent', {
      name: current.label,
    }),
    okButtonProps: { danger: true },
    onOk: async () => {
      try {
        await flowFormCategoryRemove(current.id);
        message.success(t('pages.workflow.form.deleteSuccess'));
        selectedKeys.value = [ALL_KEY];
        emit('select', undefined);
        await load();
        emit('changed');
      } catch (error) {
        window.message.error(
          error instanceof Error
            ? error.message
            : t('pages.workflow.form.categoryDeleteFailed'),
        );
      }
    },
  });
}

onMounted(load);
</script>

<template>
  <div
    class="bg-card flex h-full w-64 shrink-0 flex-col overflow-hidden rounded-lg"
  >
    <div class="flex items-center justify-between border-b px-3 py-2">
      <span class="text-[15px] font-medium">
        {{ $t('pages.workflow.form.category') }}
      </span>
      <a-button
        v-access:code="['workflow:form:category:add']"
        size="small"
        type="link"
        @click="openCreate('0')"
      >
        {{ $t('pages.common.add') }}
      </a-button>
    </div>
    <div class="shrink-0 px-2 pt-2">
      <Input
        v-model:value="searchValue"
        :placeholder="$t('pages.common.search')"
        allow-clear
      />
    </div>
    <div class="min-h-0 flex-1 overflow-y-auto px-2 py-2">
      <Skeleton :loading="loading" :paragraph="{ rows: 6 }" active>
        <Tree
          v-if="treeData.length > 0"
          v-model:expanded-keys="expandedKeys"
          :field-names="{ title: 'label', key: 'id' }"
          :selected-keys="selectedKeys"
          :show-line="{ showLeafIcon: false }"
          :tree-data="treeData"
          :virtual="false"
          block-node
          @select="handleSelect"
        >
          <template #titleRender="{ children, id, label }">
            <span class="flex w-full items-center gap-1">
              <component
                :is="nodeIcon(id, children)"
                class="shrink-0 text-[var(--ant-color-text-tertiary)]"
              />
              <span class="min-w-0">
                <span v-if="searchValue && label.includes(searchValue)">
                  {{ label.substring(0, label.indexOf(searchValue)) }}
                  <span class="text-primary">{{ searchValue }}</span>
                  {{
                    label.substring(
                      label.indexOf(searchValue) + searchValue.length,
                    )
                  }}
                </span>
                <span v-else>{{ label }}</span>
              </span>
            </span>
          </template>
        </Tree>
        <div v-else class="px-3 py-6 text-center text-xs opacity-60">
          {{ $t('pages.workflow.category.noMatch') }}
        </div>
      </Skeleton>
    </div>
    <div
      v-if="selectedCategory"
      class="flex items-center justify-end gap-2 border-t px-3 py-1.5"
    >
      <a-button
        v-access:code="['workflow:form:category:add']"
        size="small"
        type="link"
        @click="openCreate(selectedCategory.id)"
      >
        {{ $t('pages.workflow.form.addChild') }}
      </a-button>
      <a-button
        v-access:code="['workflow:form:category:edit']"
        size="small"
        type="link"
        @click="openEdit"
      >
        {{ $t('pages.common.edit') }}
      </a-button>
      <a-button
        v-access:code="['workflow:form:category:remove']"
        danger
        size="small"
        type="link"
        @click="handleDelete"
      >
        {{ $t('pages.common.delete') }}
      </a-button>
    </div>

    <Modal
      v-model:open="modalOpen"
      :confirm-loading="saving"
      :title="
        editingId
          ? $t('pages.workflow.form.editCategory')
          : $t('pages.workflow.form.createCategory')
      "
      destroy-on-close
      @ok="submit"
    >
      <Form :label-col="{ span: 6 }" :model="formModel">
        <FormItem :label="$t('pages.workflow.form.parentCategory')">
          <TreeSelect
            v-model:value="formModel.parentId"
            :disabled="parentSelectDisabled"
            :field-names="{ label: 'label', value: 'id' }"
            :tree-data="parentOptions"
            class="w-full"
            :placeholder="$t('pages.workflow.form.parentCategoryPlaceholder')"
            show-search
            tree-default-expand-all
            tree-node-filter-prop="label"
          />
        </FormItem>
        <FormItem :label="$t('pages.workflow.form.categoryName')" required>
          <Input
            v-model:value="formModel.categoryName"
            :maxlength="30"
            :placeholder="$t('pages.workflow.form.categoryNamePlaceholder')"
          />
        </FormItem>
        <FormItem :label="$t('pages.common.order')">
          <InputNumber
            v-model:value="formModel.orderNum"
            :min="0"
            class="w-full"
          />
        </FormItem>
      </Form>
    </Modal>
  </div>
</template>
