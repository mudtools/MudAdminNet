<script setup lang="ts">
import type { CategoryTree } from '@/api/workflow/category/model';
import type { UploadFile } from 'antdv-next';

import { ref } from 'vue';

import { categoryTree } from '@/api/workflow/category';
import { workflowDefinitionImport } from '@/api/workflow/definition';
import { useVbenModal } from '@/components';
import { InboxOutlined } from '@antdv-next/icons';
import { message, TreeSelect, Upload } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const UploadDragger = Upload.Dragger;

interface CategoryOption {
  children?: CategoryOption[];
  disabled?: boolean;
  title: string;
  value: number;
}

const [BasicModal, modalApi] = useVbenModal({
  onCancel: handleCancel,
  onConfirm: handleSubmit,
  onOpenChange(isOpen) {
    if (isOpen) {
      void loadCategories();
      return;
    }
    fileList.value = [];
  },
  title: '导入流程定义',
});

const fileList = ref<UploadFile[]>([]);
const categories = ref<CategoryOption[]>([]);
const categoryId = ref<number>();
const categoryLoading = ref(false);

function toOptions(nodes: CategoryTree[]): CategoryOption[] {
  return nodes.map((node) => ({
    children: node.children?.length ? toOptions(node.children) : undefined,
    // 根目录仅用于挂载分类，不能作为导入目标
    disabled: Number(node.id) === 0,
    title: node.label,
    value: Number(node.id),
  }));
}

async function loadCategories() {
  categoryLoading.value = true;
  try {
    categories.value = toOptions(await categoryTree());
    const defaultCategory = Number(modalApi.getData()?.category);
    categoryId.value =
      Number.isFinite(defaultCategory) && defaultCategory !== 0
        ? defaultCategory
        : undefined;
  } catch {
    categories.value = [];
    categoryId.value = undefined;
  } finally {
    categoryLoading.value = false;
  }
}

async function handleSubmit() {
  if (fileList.value.length !== 1) {
    message.warning('请选择一个 JSON 文件后再导入');
    return;
  }
  if (categoryId.value === undefined || categoryId.value === 0) {
    message.warning('请选择流程分类');
    return;
  }
  try {
    modalApi.modalLoading(true);
    await workflowDefinitionImport({
      file: fileList.value[0]!.originFileObj as Blob,
      category: categoryId.value,
    });
    emit('reload');
    handleCancel();
  } catch (error) {
    console.warn(error);
    // 保留弹窗与已选文件，修正或更换文件后可直接重试。
    message.error('流程导入失败，请检查 JSON 文件后重试');
  } finally {
    modalApi.modalLoading(false);
  }
}

function handleCancel() {
  modalApi.close();
  fileList.value = [];
}
</script>

<template>
  <BasicModal
    :close-on-click-modal="false"
    :fullscreen-button="false"
    title="导入流程定义"
  >
    <div class="flex flex-col gap-3">
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">流程分类</span>
        <TreeSelect
          v-model:value="categoryId"
          :loading="categoryLoading"
          :tree-data="categories"
          allow-clear
          placeholder="请选择流程分类"
          show-search
          tree-default-expand-all
          tree-node-filter-prop="title"
        />
      </div>
      <!-- z-index不设置会遮挡模板下载loading -->
      <!-- 手动处理 而不是放入文件就上传 -->
      <UploadDragger
        v-model:file-list="fileList"
        :before-upload="() => false"
        :max-count="1"
        :show-upload-list="true"
        accept="application/json"
      >
        <p class="ant-upload-drag-icon flex items-center justify-center">
          <InboxOutlined class="text-primary size-[48px]" />
        </p>
        <p class="ant-upload-text">点击或者拖拽到此处上传[json]文件</p>
      </UploadDragger>
    </div>
  </BasicModal>
</template>
